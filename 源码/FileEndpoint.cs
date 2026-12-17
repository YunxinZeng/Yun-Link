using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Security.Cryptography;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace DroidDesk {
[Flags] internal enum Access { Read=1, Write=2, Move=4, Digest=8, Replace=16, RandomRead=32 }
internal static class FileNames {
    public static string Hex(byte[] data)=>BitConverter.ToString(data).Replace("-","").ToLowerInvariant();
    public static string Badge(string id){using(var h=SHA256.Create())return Hex(h.ComputeHash(Encoding.UTF8.GetBytes(id))).Substring(0,6).ToUpperInvariant();}
    public static string Units(long bytes){
        if(bytes<0)return "—";
        double n=bytes;int i=0;
        while(n>=1024&&i<4){i++;n/=1024;}
        return n.ToString(i==0?"0":"0.##")+" "+new[]{"B","KiB","MiB","GiB","TiB"}[i];
    }
    public static void Validate(string name,bool windows){
        if(string.IsNullOrEmpty(name)||name=="."||name==".."||name.Contains("/")||name.IndexOf('\0')>=0)
            throw new IOException("名称无效或路径越界");
        if(windows&&(name.IndexOfAny(Path.GetInvalidFileNameChars())>=0||name.TrimEnd(' ','.')!=name||
            Regex.IsMatch(name,@"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|(?:LPT|COM)[0-9¹²³]) *(?:\.|$)",RegexOptions.IgnoreCase)))
            throw new IOException("Windows 无法保存「"+name+"」，请先重命名或跳过");
        if(windows?name.Length>255:AdbWire.Utf8.GetByteCount(name)>255)throw new IOException("名称过长，请先重命名");
    }
    public static bool Reserved(string name)=>Regex.IsMatch(name,@"^\.AndroidDesk-(part|trash)-[a-f0-9]{32}$",RegexOptions.IgnoreCase);
}
internal class Entry {
    public string Name {get;set;}
    public string Path,Version,Identity;
    public bool Folder,Blocked;
    public long Size {get;set;}
    public DateTime Changed {get;set;}
    public string When=>Changed.ToString("yyyy-MM-dd HH:mm");
    public string Amount=>Folder?"":FileNames.Units(Size);
    public string Kind=>Blocked?"受限":Folder?"文件夹":System.IO.Path.GetExtension(Name).TrimStart('.').ToUpperInvariant();
    public bool Same(Entry other)=>other!=null&&Folder==other.Folder&&!other.Blocked&&Identity==other.Identity&&Version==other.Version&&Size==other.Size;
}

// Paths always belong to one endpoint. No implicit fallback from a future SAF grant to ADB.
internal abstract class FileEndpoint {
    public abstract Access Capabilities {get;}
    public abstract string Root(string path);
    public abstract string Parent(string path);
    public abstract char Separator {get;}
    public string Leaf(string path)=>path.Substring(path.LastIndexOf(Separator)+1);
    public string Join(string dir,string name){
        FileNames.Validate(name,Separator=='\\');
        return dir.TrimEnd(Separator)+Separator+name;
    }
    public abstract Entry Get(string path,CancellationToken ct);
    public abstract List<Entry> List(string path,CancellationToken ct);
    public virtual List<Entry> ListForCopy(string path,CancellationToken ct)=>List(path,ct);
    public abstract long Free(string path,CancellationToken ct);
    public abstract void Make(string path,CancellationToken ct);
    public abstract void Move(string from,string to,CancellationToken ct,bool replace=false);
    public abstract void Read(string path,Action<byte[],int> consume,CancellationToken ct);
    public abstract void WriteNew(string path,Action<Action<byte[],int>> provide,CancellationToken ct);
    // Only the staging owner uses this, never recursively and never for a user deletion.
    internal abstract void RemoveOwned(string path,bool folder,CancellationToken ct);
    public virtual string Hash(string path,long length,CancellationToken ct){
        using(var sha=new SHA256Cng()){
            Read(path,(b,n)=>sha.TransformBlock(b,0,n,null,0),ct);
            sha.TransformFinalBlock(new byte[0],0,0);
            return FileNames.Hex(sha.Hash);
        }
    }
    public byte[] Bytes(string path,int limit,CancellationToken ct){
        using(var mem=new MemoryStream()){
            Read(path,(b,n)=>{
                if(mem.Length+n>limit)throw new IOException("文件超过预览上限，请保存后打开");
                mem.Write(b,0,n);
            },ct);
            return mem.ToArray();
        }
    }
    public Entry Require(string path,CancellationToken ct){
        var item=Get(path,ct);
        if(item==null||item.Blocked)throw new IOException("项目已移除、无权限或为链接，请刷新");
        return item;
    }
}

internal class LocalFileEndpoint : FileEndpoint {
    internal static void EnableLongPaths(){
        AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling",false);
        AppContext.SetSwitch("Switch.System.IO.BlockLongPaths",false);
    }
    public override Access Capabilities=>Access.Read|Access.Write|Access.Move|Access.Digest|Access.Replace|Access.RandomRead;
    public override char Separator=>'\\';
    public override string Root(string path)=>Path.GetPathRoot(path);
    public override string Parent(string path)=>Path.GetDirectoryName(path)??Root(path);
    public static string Normalize(string path){
        if(!Regex.IsMatch(path,@"^[a-zA-Z]:\\"))throw new IOException("请选择本机盘符下的绝对目录");
        foreach(var part in path.Substring(3).TrimEnd('\\').Split(new[]{'\\'},StringSplitOptions.RemoveEmptyEntries))FileNames.Validate(part,true);
        var full=Path.GetFullPath(path);
        return full.Length>3?full.TrimEnd('\\'):full;
    }
    // Only normalized drive-letter paths reach these native I/O calls.
    internal static string Native(string path)=>path.Length>=248?@"\\?\"+path:path;
    static string Display(string path)=>path.StartsWith(@"\\?\",StringComparison.Ordinal)?path.Substring(4):path;
    internal Func<string,bool> AllowedPlaceholder;
    internal void Guard(string path,CancellationToken ct){
        ct.ThrowIfCancellationRequested();
        if(!string.Equals(Normalize(path),path,StringComparison.OrdinalIgnoreCase))throw new IOException("路径不规范");
        for(string p=path;p!=null;p=Path.GetDirectoryName(p)){
            try{if((File.GetAttributes(Native(p))&FileAttributes.ReparsePoint)!=0&&AllowedPlaceholder?.Invoke(p)!=true)throw new IOException("拒绝跟随链接或联接");}
            catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
        }
    }
    Entry Info(FileSystemInfo f){
        bool folder=(f.Attributes&FileAttributes.Directory)!=0;
        bool link=(f.Attributes&FileAttributes.ReparsePoint)!=0&&AllowedPlaceholder?.Invoke(Display(f.FullName))!=true;
        return new Entry{Name=f.Name,Path=Display(f.FullName),Folder=folder,Blocked=link,Size=folder||link?0:((FileInfo)f).Length,
            Identity=f.CreationTimeUtc.Ticks.ToString(),Changed=f.LastWriteTime,Version=f.LastWriteTimeUtc.Ticks.ToString()};
    }
    public override Entry Get(string path,CancellationToken ct){
        Guard(path,ct);
        try{return Info((File.GetAttributes(Native(path))&FileAttributes.Directory)!=0?(FileSystemInfo)new DirectoryInfo(Native(path)):new FileInfo(Native(path)));}
        catch(FileNotFoundException){return null;}catch(DirectoryNotFoundException){return null;}
    }
    public override List<Entry> List(string path,CancellationToken ct){
        Guard(path,ct);
        var result=new List<Entry>();
        foreach(var item in new DirectoryInfo(Native(path)).EnumerateFileSystemInfos()){
            ct.ThrowIfCancellationRequested();
            try{result.Add(Info(item));}catch(FileNotFoundException){}
        }
        return result;
    }
    public override long Free(string path,CancellationToken ct)=>new DriveInfo(Root(path)).AvailableFreeSpace;
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CreateDirectory(string path,IntPtr security);
    public override void Make(string path,CancellationToken ct){
        Guard(path,ct);
        if(!CreateDirectory(Native(path),IntPtr.Zero))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
    }
    public override void Move(string from,string to,CancellationToken ct,bool replace=false){
        Guard(from,ct);Guard(to,ct);
        if(!string.Equals(Root(from),Root(to),StringComparison.OrdinalIgnoreCase))throw new IOException("跨盘请使用复制");
        from=Native(from);to=Native(to);
        if(replace)File.Replace(from,to,null);
        else if(Directory.Exists(from))Directory.Move(from,to);
        else File.Move(from,to);
    }
    public override void Read(string path,Action<byte[],int> consume,CancellationToken ct){
        Guard(path,ct);
        using(var f=new FileStream(Native(path),FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan)){
            byte[] b=new byte[65536];int n;
            while((n=f.Read(b,0,b.Length))>0){ct.ThrowIfCancellationRequested();consume(b,n);}
        }
    }
    public override void WriteNew(string path,Action<Action<byte[],int>> provide,CancellationToken ct){
        Guard(path,ct);
        using(var f=new FileStream(Native(path),FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,FileOptions.SequentialScan)){
            provide((b,n)=>{ct.ThrowIfCancellationRequested();f.Write(b,0,n);});
            f.Flush(true);
        }
    }
    internal override void RemoveOwned(string path,bool folder,CancellationToken ct){
        Guard(path,ct);
        if(folder)Directory.Delete(Native(path),false);else File.Delete(Native(path));
    }
}
}
