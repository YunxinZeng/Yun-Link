using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Collections.Generic;

namespace DroidDesk {
internal enum Conflict { KeepBoth, Skip, ReplaceFile, DriveWrite }
internal enum Work { Copy, Move, Recycle, Restore }
internal enum Stage { Waiting, Planning, Sending, Checking, Committing, Done, Skipped, Cancelled, Offline, Failed }

internal sealed class TransferJob {
    public readonly FileEndpoint From,To;
    public readonly string Source,Directory,NewName;
    public readonly Entry Expected;
    public Entry DriveOriginal;
    public readonly Conflict Policy;
    public readonly Work Operation;
    public readonly CancellationTokenSource Stop=new CancellationTokenSource();
    public volatile Stage State;
    public volatile string Result="",Detail="",Digest="";
    public long Count,Total=-1;
    public volatile int Lanes=1;
    public readonly Stopwatch Clock=new Stopwatch();
    internal double DataSeconds;
    internal readonly Stopwatch VerifyClock=new Stopwatch();
    internal readonly Stopwatch DataClock=new Stopwatch();
    public string Label=>new[]{"复制","移动","回收","恢复"}[(int)Operation]+"  "+(NewName??From.Leaf(Source));
    public string Status=>new[]{"等待","扫描","传输中","校验","提交中","完成","已跳过","已取消","断线","失败"}[(int)State];
    public bool Finished=>State>=Stage.Done;
    public bool Probe;
    public bool CanRetry=>!Probe&&(State==Stage.Cancelled||State==Stage.Failed||State==Stage.Offline);
    public TransferJob(FileEndpoint from,string path,FileEndpoint to,string dir,Entry expected=null,
        Conflict policy=Conflict.KeepBoth,Work work=Work.Copy,string newName=null){
        From=from;Source=path;To=to;Directory=dir;Expected=expected;Policy=policy;Operation=work;NewName=newName;
    }
    public TransferJob Again(FileEndpoint oldRemote,FileEndpoint newRemote){
        // Never carry a destructive operation across connection generations.
        if(oldRemote!=newRemote&&Operation!=Work.Copy)throw new IOException("请在新连接中重新选择要移动或回收的项目");
        return new TransferJob(From==oldRemote?newRemote:From,Source,To==oldRemote?newRemote:To,Directory,
            Expected,oldRemote==newRemote?Policy:Conflict.KeepBoth,Operation,NewName);
    }
}

internal sealed class TransferQueue {
    readonly CancellationTokenSource session=new CancellationTokenSource();
    readonly object gate=new object();
    readonly Task[] lanes=Enumerable.Repeat(Task.CompletedTask,4).ToArray();
    readonly Dictionary<string,Task> writers=new Dictionary<string,Task>(StringComparer.OrdinalIgnoreCase);
    Task tail=Task.CompletedTask;
    int lane;
    public bool Lost=>session.IsCancellationRequested;
    public Task Completion {get{lock(gate)return tail;}}
    public void Disconnect()=>session.Cancel();
    public Task Enqueue(TransferJob job){
        lock(gate){
            // Mutations and folder plans are barriers. Batch copies of distinct small
            // files on Wi-Fi can progress independently without racing a shared target.
            var port=(job.From as AdbFileEndpoint)??(job.To as AdbFileEndpoint);
            bool parallel=port?.Port.Wifi==true&&job.Operation==Work.Copy&&job.Policy==Conflict.KeepBoth&&
                job.From!=job.To&&job.Expected?.Folder==false&&job.Expected.Size<128L*1024*1024;
            if(parallel){
                int i=lane++%lanes.Length;
                var name=job.Directory+"\0"+job.Expected.Name;
                Task previous;
                var barrier=writers.TryGetValue(name,out previous)?Task.WhenAll(lanes[i],previous):lanes[i];
                var task=barrier.ContinueWith(_=>Execute(job),CancellationToken.None,TaskContinuationOptions.None,TaskScheduler.Default);
                writers[name]=lanes[i]=task;
                tail=Task.WhenAll(lanes);
                return task;
            }
            tail=tail.ContinueWith(_=>Execute(job),CancellationToken.None,TaskContinuationOptions.None,TaskScheduler.Default);
            for(int i=0;i<lanes.Length;i++)lanes[i]=tail;
            writers.Clear();
            return tail;
        }
    }
    void Execute(TransferJob job){
        job.Clock.Start();
        using(var linked=CancellationTokenSource.CreateLinkedTokenSource(session.Token,job.Stop.Token)){
            try{
                var ct=linked.Token;
                ct.ThrowIfCancellationRequested();
                job.State=Stage.Planning;
                Transfers.Run(job,ct);
                if(job.State!=Stage.Skipped)job.State=Stage.Done;
            }catch(Exception ex){
                var error=ex is AggregateException errors?errors.Flatten().InnerExceptions.OrderByDescending(e=>e is Disconnected).First().GetBaseException():ex.GetBaseException();
                bool lost=Lost||(!job.Stop.IsCancellationRequested&&(error is Disconnected||error is System.Net.Sockets.SocketException));
                var cleanup=job.Detail;
                job.Detail=lost?"通道已失效，请核对原设备后重试":job.Stop.IsCancellationRequested?"已停止":error.Message;
                if(cleanup.Length>0)job.Detail+=" · "+cleanup;
                if(job.State==Stage.Committing)job.Detail+=" · 请先刷新核对提交结果";
                if(lost)session.Cancel();
                job.State=lost?Stage.Offline:job.Stop.IsCancellationRequested?Stage.Cancelled:Stage.Failed;
            }finally{job.Clock.Stop();}
        }
    }
}


// A user-started, single-device throughput test using the normal transfer queue.
// No listener, no cross-device discovery. Only remove known, verified test bytes.
internal static class SpeedProbe {
    const long bytes=256L<<20;
    static string Result(TransferJob job,string direction){
        double t=job.DataClock.Elapsed.TotalSeconds;
        return direction+" "+(bytes/1048576.0/t).ToString("0.00")+" MiB/s   ·   "+(bytes*8e-6/t).ToString("0")+" Mbps"+
            "    "+job.Lanes+" 路\n传输 "+t.ToString("0.00")+" 秒    校验 "+job.VerifyClock.Elapsed.TotalSeconds.ToString("0.00")+
            " 秒    全程 "+job.Clock.Elapsed.TotalSeconds.ToString("0.00")+" 秒";
    }
    static void Clean(FileEndpoint ep,Entry owner,string[] names,string digest){
        if(owner==null)return;
        using(var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(45))){
            var ct=deadline.Token;
            var now=ep.Require(owner.Path,ct);
            if(!now.Folder||now.Identity!=owner.Identity||!FileNames.Reserved(now.Name))throw new IOException("测速目录已变化");
            foreach(var name in names){
                var path=ep.Join(owner.Path,name);
                var f=ep.Get(path,ct);
                if(f==null)continue;
                if(f.Folder||f.Blocked||f.Size!=bytes||ep.Hash(path,bytes,ct)!=digest||!f.Same(ep.Get(path,ct)))
                    throw new IOException("测速文件已变化");
                ep.RemoveOwned(path,false,ct);
            }
            ep.RemoveOwned(owner.Path,true,ct);
        }
    }
    internal static string Run(AdbFileEndpoint remote,string home,Action<TransferJob> show,CancellationToken ct){
        var local=new LocalFileEndpoint();
        string id=".AndroidDesk-part-"+Guid.NewGuid().ToString("N");
        string folder="/sdcard/Download",name="AndroidDesk-测速.bin",back="AndroidDesk-回读.bin";
        var l=local.Join(home,id);var r=remote.Join(folder,id);
        var q=new TransferQueue();
        string digest="",message="";
        Entry a=null,b=null;
        try{
            ct.ThrowIfCancellationRequested();
            if(local.Free(home,ct)<3*bytes||remote.Free(folder,ct)<3*bytes)throw new IOException("测速需两端各有 768 MiB 可用空间");
            local.Make(l,ct);a=local.Require(l,ct);
            string file=local.Join(l,name);
            var buffer=new byte[1<<20];
            using(var rng=RandomNumberGenerator.Create())
            using(var hash=new SHA256Cng()){
                local.WriteNew(file,send=>{
                    for(long pos=0;pos<bytes;pos+=buffer.Length){
                        rng.GetBytes(buffer);
                        hash.TransformBlock(buffer,0,buffer.Length,null,0);
                        send(buffer,buffer.Length);
                    }
                },CancellationToken.None);
                hash.TransformFinalBlock(new byte[0],0,0);
                digest=FileNames.Hex(hash.Hash);
            }
            ct.ThrowIfCancellationRequested();
            remote.Make(r,ct);b=remote.Require(r,ct);
            Action<TransferJob> copy=job=>{
                ct.ThrowIfCancellationRequested();
                job.Probe=true;
                using(ct.Register(()=>job.Stop.Cancel())){
                    show(job);
                    q.Enqueue(job).GetAwaiter().GetResult();
                }
                if(job.State!=Stage.Done||job.Count!=bytes||job.Digest!=digest)
                    throw new IOException(job.Status+" "+job.Detail);
            };
            var up=new TransferJob(local,file,remote,r,null,Conflict.Skip);copy(up);
            var down=new TransferJob(remote,up.Result,local,l,null,Conflict.Skip,Work.Copy,back);copy(down);
            message=Result(up,"上传")+"\n\n"+Result(down,"下载")+"\n\n256 MiB · SHA-256 双向一致";
        }catch(Exception ex){message="测速未完成 · "+ex.GetBaseException().Message;}
        finally{
            try{Clean(remote,b,new[]{name},digest);}catch{message+="\n设备清理未确认 · "+r;}
            try{Clean(local,a,new[]{name,back},digest);}catch{message+="\n本机清理未确认 · "+l;}
        }
        return message;
    }
}

// Large wireless uploads share a cursor. Keep the working set bounded, amortize
// ADB shell setup, then shorten assignments as the remaining queue drains.
internal sealed class UploadRanges {
    readonly object gate=new object();
    readonly long length;
    readonly int lanes;
    long next;
    internal UploadRanges(long length,int lanes){
        if(length<0||lanes<=0)throw new ArgumentOutOfRangeException();
        this.length=length;this.lanes=lanes;
    }
    internal bool Take(out long offset,out long count){
        const long unit=32L<<20;
        lock(gate){
            offset=next;
            long remaining=length-next;
            long blocks=Math.Max(1,Math.Min(8,remaining/lanes/2/unit));
            count=Math.Min(remaining,blocks*unit);
            if(remaining-count<unit/2)count=remaining;
            next+=count;
            return count>0;
        }
    }
}

internal static class Transfers {
    sealed class Node {
        public Entry Source;
        public List<Node> Children;
    }
    static Node Plan(FileEndpoint from,Entry item,FileEndpoint to,ref long bytes,CancellationToken ct,int depth=0){
        ct.ThrowIfCancellationRequested();
        if(depth>128||item.Blocked||FileNames.Reserved(item.Name))throw new IOException("目录过深或包含链接、回收项目或临时数据，请分开选择");
        var node=new Node{Source=item};
        if(!item.Folder){bytes=checked(bytes+item.Size);return node;}
        var children=from.ListForCopy(item.Path,ct);
        node.Children=new List<Node>();
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var child in children){
            FileNames.Validate(child.Name,to.Separator=='\\');
            if(!names.Add(child.Name))throw new IOException("目录中有同名或大小写冲突，请先重命名");
            node.Children.Add(Plan(from,child,to,ref bytes,ct,depth+1));
        }
        return node;
    }
    static void Unchanged(FileEndpoint ep,Entry original,CancellationToken ct){
        if(!original.Same(ep.Get(original.Path,ct)))throw new IOException("源项目已变化，请刷新并重新选择");
    }
    static void Recheck(FileEndpoint ep,Node node,CancellationToken ct){
        Unchanged(ep,node.Source,ct);
        if(node.Children!=null)foreach(var child in node.Children)Recheck(ep,child,ct);
    }

    // A staging directory is created exclusively. Cleanup is bounded to tracked names
    // under the same directory identity. Foreign additions cause rmdir to fail closed.
    sealed class StageArea : IDisposable {
        readonly FileEndpoint endpoint;
        readonly Entry owner;
        readonly List<KeyValuePair<string,bool>> items=new List<KeyValuePair<string,bool>>();
        readonly TransferJob job;
        public readonly string Root;
        public bool Retain;
        public StageArea(TransferJob job,string dir,bool trash,CancellationToken ct){
            this.job=job;endpoint=job.To;
            Root=endpoint.Join(dir,".AndroidDesk-"+(trash?"trash-":"part-")+Guid.NewGuid().ToString("N"));
            endpoint.Make(Root,ct);
            owner=endpoint.Require(Root,ct);
        }
        public void Track(string path,bool folder){
            if(!path.StartsWith(Root+endpoint.Separator,StringComparison.Ordinal))throw new IOException("任务路径异常");
            lock(items)items.Add(new KeyValuePair<string,bool>(path,folder));
        }
        public void Committed(){items.Clear();}
        public void Dispose(){
            if(Retain)return;
            using(var limit=new CancellationTokenSource(TimeSpan.FromSeconds(12))){
                try{
                    var now=endpoint.Get(Root,limit.Token);
                    if(now==null)return;
                    if(!now.Folder||now.Identity!=owner.Identity)throw new IOException();
                    for(int i=items.Count-1;i>=0;i--){
                        var p=items[i];
                        var e=endpoint.Get(p.Key,limit.Token);
                        if(e!=null&&e.Folder==p.Value)endpoint.RemoveOwned(p.Key,p.Value,limit.Token);
                    }
                    endpoint.RemoveOwned(Root,true,limit.Token);
                }catch{job.Result=Root;job.Detail="清理未确认，已保留临时目录";}
            }
        }
    }
    // Separate sync streams work around per-stream backpressure on high latency Wi-Fi.
    // A read share excludes writers. The device assembles only inside our private stage.
    static void Striped(TransferJob job,Entry src,string target,StageArea area,AdbFileEndpoint adb,CancellationToken ct){
        const int lanes=4;
        var parts=Enumerable.Range(0,lanes).Select(i=>adb.Join(adb.Parent(target),".chunk-"+Guid.NewGuid().ToString("N"))).ToArray();
        job.Lanes=lanes;
        using(var readLock=File.Open(LocalFileEndpoint.Native(src.Path),FileMode.Open,FileAccess.Read,FileShare.Read))
        using(var linked=CancellationTokenSource.CreateLinkedTokenSource(ct)){
            var token=linked.Token;
            var hash=Task.Run(()=>job.From.Hash(src.Path,src.Size,token),token);
            job.DataClock.Start();
            try{
                Parallel.For(0,lanes,new ParallelOptions{CancellationToken=token,MaxDegreeOfParallelism=lanes},i=>{
                    long begin=src.Size/lanes*i;
                    long left=(i==lanes-1?src.Size:src.Size/lanes*(i+1))-begin;
                    using(var file=File.Open(LocalFileEndpoint.Native(src.Path),FileMode.Open,FileAccess.Read,FileShare.Read)){
                        file.Position=begin;
                        adb.WriteNew(parts[i],send=>{
                            area.Track(parts[i],false);
                            var buffer=new byte[65536];
                            while(left>0){
                                token.ThrowIfCancellationRequested();
                                int n=file.Read(buffer,0,(int)Math.Min(buffer.Length,left));
                                if(n==0)throw new IOException("源文件缩短");
                                send(buffer,n);left-=n;Interlocked.Add(ref job.Count,n);
                            }
                        },token);
                    }
                });
                job.DataClock.Stop();
                job.State=Stage.Checking;
                area.Track(target,false);
                adb.Assemble(parts,target,src.Size,ct);
                foreach(var path in parts)adb.RemoveOwned(path,false,ct);
                job.Digest=hash.GetAwaiter().GetResult();
                if(adb.Require(target,ct).Size!=src.Size||adb.Hash(target,src.Size,ct)!=job.Digest)
                    throw new IOException("并行传输校验失败，未提交");
                Unchanged(job.From,src,ct);
            }finally{
                job.DataClock.Stop();linked.Cancel();
                try{hash.GetAwaiter().GetResult();}catch{}
            }
        }
    }
    // Disjoint byte ranges, one exclusive staging name. The ADB transport, boot,
    // serial, path components and inode are checked for every worker.
    static void Ranged(TransferJob job,Entry src,string target,StageArea area,AdbFileEndpoint adb,CancellationToken ct){
        bool upload=adb==job.To;
        var local=(LocalFileEndpoint)(upload?job.From:job.To);
        var path=upload?src.Path:target;
        local.Guard(path,ct);
        Entry remote=src;
        bool scheduled=upload&&src.Size>=(512L<<20);
        int standard=adb.Port.Info.WifiStandard;
        int lanes=job.Lanes=scheduled&&adb.Port.Wifi&&(standard==6||standard==8)?8:4;
        var ranges=scheduled?new UploadRanges(src.Size,lanes):null;
        if(upload){
            adb.Reserve(target,ct);
            area.Track(target,false);
            remote=adb.Require(target,ct);
            if(remote.Size!=0)throw new IOException("临时文件已改变");
        }
        using(var file=new FileStream(LocalFileEndpoint.Native(path),upload?FileMode.Open:FileMode.CreateNew,
            upload?FileAccess.Read:FileAccess.ReadWrite,upload?FileShare.Read:FileShare.ReadWrite,65536,FileOptions.RandomAccess))
        using(var linked=CancellationTokenSource.CreateLinkedTokenSource(ct)){
            if(!upload){
                area.Track(target,false);
                file.SetLength(src.Size);
            }
            var token=linked.Token;
            // Read the source digest while the network is busy, then independently
            // hash the completed destination. Never commit a partial or stale file.
            var hash=Task.Run(()=>job.From.Hash(src.Path,src.Size,token),token);
            job.DataClock.Start();
            try{
                Parallel.For(0,lanes,new ParallelOptions{CancellationToken=token,MaxDegreeOfParallelism=lanes},i=>{
                    long start=src.Size/lanes*i;
                    long left=(i==lanes-1?src.Size:src.Size/lanes*(i+1))-start;
                    using(var f=new FileStream(LocalFileEndpoint.Native(path),FileMode.Open,upload?FileAccess.Read:FileAccess.Write,
                        upload?FileShare.Read:FileShare.ReadWrite,262144,FileOptions.SequentialScan)){
                        if(upload){
                            var b=new byte[65536];
                            while(ranges==null||ranges.Take(out start,out left)){
                                token.ThrowIfCancellationRequested();
                                f.Position=start;
                                adb.Range(target,remote,start,left,token,source:send=>{
                                    while(left>0){
                                        token.ThrowIfCancellationRequested();
                                        int n=f.Read(b,0,(int)Math.Min(left,b.Length));
                                        if(n<=0)throw new EndOfStreamException("源文件缩短");
                                        send(b,n);
                                        left-=n;Interlocked.Add(ref job.Count,n);
                                    }
                                });
                                if(left!=0)throw new IOException("未发送完整分段");
                                if(ranges==null)break;
                            }
                        }else{
                            f.Position=start;
                            adb.Range(src.Path,src,start,left,token,sink:(b,n)=>{
                                token.ThrowIfCancellationRequested();
                                if(n>left)throw new IOException("接收数据超出区间");
                                f.Write(b,0,n);
                                left-=n;Interlocked.Add(ref job.Count,n);
                            });
                        }
                        if(left!=0)throw new IOException("未收到完整分段");
                    }
                });
                if(!upload)file.Flush(true);
            }catch{
                linked.Cancel();try{hash.GetAwaiter().GetResult();}catch{}
                throw;
            }finally{job.DataClock.Stop();}
            job.State=Stage.Checking;
            job.VerifyClock.Start();
            try{
                job.Digest=hash.GetAwaiter().GetResult();
                if(job.To.Require(target,ct).Size!=src.Size)throw new IOException("目标长度不一致");
                // Windows' normal read handle denies concurrent writes. Drop all
                // writable handles before opening the destination for verification.
                if(!upload)file.Dispose();
                if(job.To.Hash(target,src.Size,ct)!=job.Digest)throw new IOException("SHA-256 不一致，未提交");
                Unchanged(job.From,src,ct);
            }finally{job.VerifyClock.Stop();}
        }
    }
    static void Copy(TransferJob job,Node node,string target,StageArea area,CancellationToken ct){
        var item=node.Source;
        ct.ThrowIfCancellationRequested();
        if(item.Folder){
            job.To.Make(target,ct);
            area.Track(target,true);
            foreach(var child in node.Children)Copy(job,child,job.To.Join(target,child.Source.Name),area,ct);
            return;
        }
        job.State=Stage.Sending;
        var device=(job.From as AdbFileEndpoint)??(job.To as AdbFileEndpoint);
        if(item.Size>=128L*1024*1024&&device?.ParallelLink==true&&
            (job.From is LocalFileEndpoint||job.To is LocalFileEndpoint)&&device.SupportsRanges(ct)){
            Ranged(job,item,target,area,device,ct);return;
        }
        if(job.To is AdbFileEndpoint adb&&adb.Port.Wifi&&job.From is LocalFileEndpoint&&item.Size>=128L*1024*1024&&
            adb.Free(area.Root,ct)>2*item.Size+67108864){
            Striped(job,item,target,area,adb,ct);return;
        }
        long sent=0;
        string digest;
        using(var hash=new SHA256Cng()){
            job.DataClock.Start();
            try{
                job.To.WriteNew(target,send=>{
                    area.Track(target,false);
                    job.From.Read(item.Path,(b,n)=>{
                        ct.ThrowIfCancellationRequested();
                        if(sent+n>item.Size)throw new IOException("源文件在读取时增长");
                        hash.TransformBlock(b,0,n,null,0);
                        send(b,n);
                        sent+=n;Interlocked.Add(ref job.Count,n);
                    },ct);
                },ct);
            }finally{job.DataClock.Stop();job.DataSeconds=job.DataClock.Elapsed.TotalSeconds;}
            hash.TransformFinalBlock(new byte[0],0,0);
            digest=FileNames.Hex(hash.Hash);
        }
        job.State=Stage.Checking;
        if(sent!=item.Size||job.To.Require(target,ct).Size!=sent)throw new IOException("长度不一致，未提交");
        job.VerifyClock.Start();
        try{if(job.To.Hash(target,sent,ct)!=digest)throw new IOException("SHA-256 不一致，未提交");}
        finally{job.VerifyClock.Stop();}
        Unchanged(job.From,item,ct);
        job.Digest=digest;
    }
    static string Unique(FileEndpoint ep,string dir,string name,bool folder,CancellationToken ct){
        var dot=folder?-1:name.LastIndexOf('.');
        var stem=dot<1?name:name.Substring(0,dot);
        var suffix=dot<1?"":name.Substring(dot);
        for(int n=2;n<=10000;n++){
            var p=ep.Join(dir,stem+" ("+n+")"+suffix);
            if(ep.Get(p,ct)==null)return p;
        }
        throw new IOException("同名项目过多，请重新命名");
    }
    public static void Run(TransferJob job,CancellationToken ct){
        var from=job.From;var to=job.To;
        var src=from.Require(job.Source,ct);
        if(job.Expected!=null&&!job.Expected.Same(src))throw new IOException("项目已变化，请刷新并重新选择");
        if(src.Path==from.Root(src.Path)||FileNames.Reserved(src.Name)&&job.Operation!=Work.Restore)
            throw new IOException("不能操作存储根目录或内部任务目录");
        if(job.Operation==Work.Recycle||job.Operation==Work.Restore){
            if(from!=to)throw new IOException("只能在原设备恢复");
            if(job.Operation==Work.Recycle)Recycle(job,src,ct);else Restore(job,src,ct);
            return;
        }
        if(!to.Require(job.Directory,ct).Folder)throw new IOException("目标目录已移除");
        string name=job.NewName??src.Name;
        if(FileNames.Reserved(name))throw new IOException("此名称已保留");
        string target=to.Join(job.Directory,name);
        if(from==to&&src.Folder&&(job.Directory+to.Separator).StartsWith(src.Path+to.Separator,StringComparison.OrdinalIgnoreCase))
            throw new IOException("不能将目录放入自身或子目录");
        var old=to.Get(target,ct);
        if(job.Operation==Work.Move){
            if(from!=to||old!=null)throw new IOException("移动仅限同一端的空闲位置，请先检查重名");
            Unchanged(from,src,ct);
            job.State=Stage.Committing;
            to.Move(src.Path,target,ct);
            job.Result=target;
            return;
        }
        bool replace=false,drive=job.Policy==Conflict.DriveWrite;
        if(drive&&(old==null?job.DriveOriginal!=null:!old.Same(job.DriveOriginal)||old.Folder||src.Folder))
            throw new IOException("盘符写入时原件有变化");
        if(old!=null){
            if(job.Policy==Conflict.Skip){job.State=Stage.Skipped;return;}
            replace=job.Policy==Conflict.ReplaceFile&&!old.Folder&&!src.Folder&&
                to.Capabilities.HasFlag(Access.Replace)&&!(from==to&&string.Equals(src.Path,target,StringComparison.OrdinalIgnoreCase));
            if(!replace&&!drive)target=Unique(to,job.Directory,name,src.Folder,ct);
        }
        long size=0;
        var tree=Plan(from,src,to,ref size,ct);
        Interlocked.Exchange(ref job.Total,size);
        var free=to.Free(job.Directory,ct);
        if(free>=0&&free<size)throw new IOException("目标空间不足，至少需要 "+FileNames.Units(size));
        using(var area=new StageArea(job,job.Directory,false,ct)){
            var payload=to.Join(area.Root,name);
            Copy(job,tree,payload,area,ct);
            job.State=Stage.Checking;
            if(src.Folder)Recheck(from,tree,ct);
            if(replace)Unchanged(to,old,ct);
            ct.ThrowIfCancellationRequested();
            job.State=Stage.Committing;
            if(drive&&old!=null){
                var keep=new TransferJob(to,target,to,job.Directory,old,Conflict.KeepBoth,Work.Recycle);
                Run(keep,ct);
                try{to.Move(payload,target,ct);}
                catch{
                    try{Run(new TransferJob(to,keep.Result,to,job.Directory,null,Conflict.KeepBoth,Work.Restore),CancellationToken.None);}
                    catch{throw new IOException("原件仍保留在回收站，请核对目标");}
                    throw;
                }
            }else to.Move(payload,target,ct,replace);
            area.Committed();
            job.Result=target;
            job.Detail=src.Folder?"目录内文件均已校验":"SHA-256 通过";
        }
    }

    const string Manifest="restore.ad";
    // Android FUSE may update directory mtime when moving it across parents.
    static bool Moved(Entry before,Entry after)=>before.Folder?
        after!=null&&after.Folder&&before.Identity==after.Identity:before.Same(after);
    static void Recycle(TransferJob job,Entry src,CancellationToken ct){
        var ep=job.From;var parent=ep.Parent(src.Path);
        using(var area=new StageArea(job,parent,true,ct)){
            var record=ep.Join(area.Root,Manifest);
            var data=AdbWire.Utf8.GetBytes("AndroidDesk/1\n"+Convert.ToBase64String(AdbWire.Utf8.GetBytes(src.Path))+"\n"+src.Identity+"\n"+src.Version+"\n"+src.Size);
            ep.WriteNew(record,send=>{area.Track(record,false);send(data,data.Length);},ct);
            if(!data.SequenceEqual(ep.Bytes(record,16384,ct)))throw new IOException("恢复记录校验失败");
            var dest=ep.Join(area.Root,src.Name);
            if(string.Equals(src.Name,Manifest,StringComparison.OrdinalIgnoreCase))dest=ep.Join(area.Root,"payload");
            Unchanged(ep,src,ct);
            job.State=Stage.Committing;
            area.Retain=true;
            ep.Move(src.Path,dest,ct);
            job.Result=area.Root;
            if(!Moved(src,ep.Get(dest,ct)))throw new IOException("已保留回收目录，请核对文件");
            job.Detail="可从原目录的回收站恢复";
        }
    }
    public static string Original(FileEndpoint ep,Entry bin,CancellationToken ct,out Entry payload){
        if(!bin.Folder||!FileNames.Reserved(bin.Name)||!bin.Name.StartsWith(".AndroidDesk-trash-",StringComparison.Ordinal))
            throw new IOException("回收记录无效");
        var data=AdbWire.Utf8.GetString(ep.Bytes(ep.Join(bin.Path,Manifest),16384,ct)).Split('\n');
        if(data.Length!=5||data[0]!="AndroidDesk/1")throw new IOException("恢复记录已损坏");
        var dest=AdbWire.Utf8.GetString(Convert.FromBase64String(data[1]));
        var name=ep.Leaf(dest);
        if(ep.Join(ep.Parent(bin.Path),name)!=dest||FileNames.Reserved(name))throw new IOException("原目录已改变");
        payload=ep.Require(ep.Join(bin.Path,string.Equals(name,Manifest,StringComparison.OrdinalIgnoreCase)?"payload":name),ct);
        if(payload.Identity!=data[2]||(!payload.Folder&&payload.Version!=data[3])||payload.Size.ToString()!=data[4])throw new IOException("回收项目有变化，请手动核对");
        return dest;
    }
    static void Restore(TransferJob job,Entry bin,CancellationToken ct){
        var ep=job.From;
        var dest=Original(ep,bin,ct,out var item);
        if(ep.Get(dest,ct)!=null)throw new IOException("原位置已有同名项目，请先改名");
        job.State=Stage.Committing;
        ep.Move(item.Path,dest,ct);
        if(!Moved(item,ep.Get(dest,ct)))throw new IOException("请刷新核对恢复结果");
        job.Result=dest;
        try{
            ep.RemoveOwned(ep.Join(bin.Path,Manifest),false,ct);
            ep.RemoveOwned(bin.Path,true,ct);
        }catch{job.Detail="恢复成功，空回收目录未清理";}
    }
}
}
