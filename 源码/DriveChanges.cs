using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace DroidDesk {
internal sealed partial class NativeDrive {
    FileSystemWatcher watcher;
    readonly ConcurrentQueue<FileSystemEventArgs> events=new ConcurrentQueue<FileSystemEventArgs>();
    readonly LocalFileEndpoint local=new LocalFileEndpoint();
    readonly Dictionary<string,string> saved=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    volatile bool flushing;
    public bool Busy=>flushing||!events.IsEmpty;
    public volatile bool NeedsReview;
    void Watch(){
        local.AllowedPlaceholder=p=>known.ContainsKey(p)&&PlaceholderState(p,out var clean);
        watcher=new FileSystemWatcher(Cache){IncludeSubdirectories=true,InternalBufferSize=65536,
            NotifyFilter=NotifyFilters.FileName|NotifyFilters.DirectoryName|NotifyFilters.Size|NotifyFilters.LastWrite};
        FileSystemEventHandler enqueue=(s,e)=>events.Enqueue(e);
        watcher.Created+=enqueue;watcher.Changed+=enqueue;watcher.Deleted+=enqueue;watcher.Renamed+=(s,e)=>events.Enqueue(e);
        watcher.Error+=(s,e)=>{NeedsReview=true;Last="目录通知异常，请保留本机缓存核对";};
        watcher.EnableRaisingEvents=true;
        Task.Run((Func<Task>)Flush);
    }
    async Task Flush(){
        while(!stop.IsCancellationRequested){
            await Task.Delay(350);
            FileSystemEventArgs evt;
            if(events.IsEmpty)continue;
            flushing=true;
            try{
                var updates=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var deleted=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                while(events.TryDequeue(out evt)){
                    if(stop.IsCancellationRequested)return;
                    try{
                        if(evt is RenamedEventArgs move){
                            if(known.ContainsKey(move.OldFullPath))Rename(move.OldFullPath,move.FullPath);
                            updates.Remove(move.OldFullPath);
                        }
                        if(evt.ChangeType==WatcherChangeTypes.Deleted)deleted.Add(evt.FullPath);
                        else deleted.Remove(evt.FullPath);
                        updates.Add(evt.FullPath);
                    }catch(Exception ex){Failure(ex);}
                }
                foreach(var p in updates.OrderBy(x=>x.Length)){
                    if(stop.IsCancellationRequested)return;
                    try{Sync(p,deleted.Contains(p));}
                    catch(IOException ex)when((ex.HResult&65535)==32||(ex.HResult&65535)==33){
                        events.Enqueue(new FileSystemEventArgs(WatcherChangeTypes.Changed,Path.GetDirectoryName(p),Path.GetFileName(p)));
                        Last="等待文件关闭 · "+Path.GetFileName(p);
                    }
                    catch(Exception ex){Failure(ex);}
                }
            }finally{flushing=false;}
        }
    }
    void Failure(Exception ex){
        NeedsReview=true;Last="请保留缓存 · "+ex.GetBaseException().Message;
        Trace?.Invoke("writeback "+ex);
    }
    string Target(string localPath){
        if(!localPath.StartsWith(Cache+"\\",StringComparison.OrdinalIgnoreCase))throw new IOException("超出挂载范围");
        var path=Root;
        foreach(var part in localPath.Substring(Cache.Length+1).Split('\\')){
            FileNames.Validate(part,true);
            if(FileNames.Reserved(part))throw new IOException("名称保留");
            path=ep.Join(path,part);
        }
        return path;
    }
    void Rename(string oldPath,string newPath){
        var ct=stop.Token;
        var src=known[oldPath];var dest=Target(newPath);
        if(known.ContainsKey(newPath))throw new IOException("同名冲突，原件未覆盖");
        Transfers.Run(new TransferJob(ep,src.Path,ep,ep.Parent(dest),src,Conflict.KeepBoth,Work.Move,ep.Leaf(dest)),ct);
        foreach(var p in known.Keys.Where(x=>x.Equals(oldPath,StringComparison.OrdinalIgnoreCase)||x.StartsWith(oldPath+"\\",StringComparison.OrdinalIgnoreCase)).ToArray()){
            if(known.TryRemove(p,out var old)){
                var updated=newPath+p.Substring(oldPath.Length);
                old.Path=Target(updated);old.Name=Path.GetFileName(updated);
                known[updated]=old;
                if(saved.ContainsKey(p)){saved[updated]=saved[p];saved.Remove(p);}
            }
        }
        known[newPath]=ep.Require(dest,ct);
        Last="已移动 · "+Path.GetFileName(newPath);
    }
    void Sync(string path,bool deleted){
        var ct=stop.Token;
        var target=Target(path);
        known.TryGetValue(path,out var old);
        if(!File.Exists(path)&&!Directory.Exists(path)){
            if(old==null||!deleted)return;
            // Never interpret a failed local probe as a delete.
            try{File.GetAttributes(path);return;}catch(FileNotFoundException){}catch(DirectoryNotFoundException){return;}
            if(!known.ContainsKey(Path.GetDirectoryName(path)))return;
            Transfers.Run(new TransferJob(ep,old.Path,ep,ep.Parent(old.Path),old,Conflict.KeepBoth,Work.Recycle),ct);
            known.TryRemove(path,out _);saved.Remove(path);
            Last="已回收 · "+old.Name;
            return;
        }
        if(old!=null&&PlaceholderState(path,out bool clean)&&(old.Folder||clean))return;
        var current=local.Require(path,ct);
        var signature=current.Identity+"-"+current.Version+"-"+current.Size;
        if(old!=null&&saved.TryGetValue(path,out var stamp)&&stamp==signature)return;
        if(current.Folder){
            if(old==null){ep.Make(target,ct);known[path]=ep.Require(target,ct);}
            return;
        }
        using(var guard=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
            Last="正在写回 · "+current.Name;
            var job=new TransferJob(local,path,ep,ep.Parent(target),current,Conflict.DriveWrite){DriveOriginal=old};
            Writing=job;
            try{Transfers.Run(job,ct);}finally{Writing=null;}
            known[path]=ep.Require(target,ct);
            saved[path]=signature;
            Last="写回校验通过 · "+current.Name;
            Trace?.Invoke("write "+job.Count+" "+job.Digest);
        }
    }
}
}
