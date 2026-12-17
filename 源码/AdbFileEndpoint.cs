using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace DroidDesk {
internal sealed class AdbFileEndpoint : FileEndpoint {
    public readonly Port Port;
    public const string Storage="/sdcard";
    public override Access Capabilities=>Access.Read|Access.Write|Access.Move|Access.Digest;
    public override string Root(string path)=>Storage;
    public override char Separator=>'/';
    public override string Parent(string path)=>path==Storage?Storage:path.Substring(0,path.LastIndexOf('/'));
    public AdbFileEndpoint(Port port){Port=port;}
    // ADB shell v2 receives UTF-8 directly. No Windows argument interpolation or cmd.exe.
    internal static string Q(string value)=>"'"+value.Replace("'","'\\''")+"'";
    static string CheckPath(string path){
        if(path==Storage)return "";
        if(!path.StartsWith(Storage+"/",StringComparison.Ordinal))throw new IOException("超出共享存储范围");
        var prefix=Storage;
        var check=new System.Text.StringBuilder();
        foreach(var name in path.Substring(Storage.Length+1).Split('/')){
            FileNames.Validate(name,false);
            prefix+="/"+name;
            check.Append("[ ! -L ").Append(Q(prefix)).Append(" ] || exit 93; ");
        }
        return check.ToString();
    }
    string Run(string path,string command,CancellationToken ct,int timeout=30000,Action<byte[],int> sink=null,Action<Action<byte[],int>> source=null){
        if(!Port.Ready||Port.Info.RawSerial==null)throw new Disconnected();
        var guard="[ \"$(getprop ro.serialno)\" = "+Q(Port.Info.RawSerial)+" ] || exit 91; ";
        if(!string.IsNullOrEmpty(Port.Info.Boot))
            guard+="[ \"$(cat /proc/sys/kernel/random/boot_id)\" = "+Q(Port.Info.Boot)+" ] || exit 91; ";
        using(var wire=new AdbWire(Port,ct,timeout))
            return wire.Shell(guard+CheckPath(path)+command,sink,source);
    }
    const string Format=@" -printf '%M\000%s\000%T@\000%i\000%p\000'";
    internal List<Entry> Decode(string text,string parent,bool single){
        var fields=text.Split('\0');
        if(fields.Length%5!=1||fields.Last()!="")throw new InvalidDataException("设备返回了不完整的目录记录");
        var result=new List<Entry>();
        for(int i=0;i<fields.Length-1;i+=5){
            var type=fields[i][0];var path=fields[i+4].TrimEnd('/');
            if(single?path!=parent:Parent(path)!=parent)throw new IOException("目录记录越界");
            var name=Leaf(path);
            FileNames.Validate(name,false);
            long size=long.Parse(fields[i+1],CultureInfo.InvariantCulture);
            long time=long.Parse(fields[i+2].Split('.')[0],CultureInfo.InvariantCulture);
            result.Add(new Entry{Path=path,Name=name,Folder=type=='d',Blocked=type!='d'&&type!='-',Size=type=='d'?0:size,
                Changed=DateTimeOffset.FromUnixTimeSeconds(time).LocalDateTime,Version=fields[i+2],Identity=fields[i+3]});
        }
        return result;
    }
    public override List<Entry> ListForCopy(string path,CancellationToken ct){
        var q=Q(path+"/");
        return Decode(Run(path,"find "+q+" -mindepth 1 -maxdepth 1"+Format,ct),path,false);
    }
    public override List<Entry> List(string path,CancellationToken ct){
        string q=Q(path+"/");
        var command="[ -d "+q+" ] || exit 94; [ -r "+q+" ] && [ -x "+q+" ] || exit 92; "+
            "find "+q+" -mindepth 1 -maxdepth 1 -readable"+Format;
        return Decode(Run(path,command,ct),path,false);
    }
    public override Entry Get(string path,CancellationToken ct){
        var q=Q(path==Storage?path+"/":path);
        var cmd="[ -x "+Q(Parent(path))+" ] || exit 92; if [ -e "+q+" ]; then find "+q+" -maxdepth 0"+Format+"; fi";
        return Decode(Run(path,cmd,ct),path,true).SingleOrDefault();
    }
    public override long Free(string path,CancellationToken ct){
        var raw=Run(path,"stat -f -c '%a %S' "+Q(path+"/"),ct).Trim().Split(' ');
        return checked(long.Parse(raw[0])*long.Parse(raw[1]));
    }
    public override void Make(string path,CancellationToken ct){
        if(path==Storage)throw new IOException("不可修改存储根目录");
        Run(path,"mkdir "+Q(path),ct);
    }
    public override void Move(string from,string to,CancellationToken ct,bool replace=false){
        if(replace||from==Storage||to==Storage)throw new IOException("设备端仅允许移至新名称");
        string a=Q(from),b=Q(to);
        Run(from,CheckPath(to)+"[ ! -e "+b+" ] || exit 94; mv -nT "+a+" "+b+" && [ ! -e "+a+" ] && [ -e "+b+" ] || exit 94",ct);
    }
    public override void Read(string path,Action<byte[],int> consume,CancellationToken ct){
        Run(path,"[ -f "+Q(path)+" ] && [ -r "+Q(path)+" ] || exit 92",ct);
        using(var wire=new AdbWire(Port,ct))wire.Pull(path,consume);
    }
    public override void WriteNew(string path,Action<Action<byte[],int>> provide,CancellationToken ct){
        Run(path,"[ ! -e "+Q(path)+" ] || exit 94",ct);
        using(var wire=new AdbWire(Port,ct))wire.Push(path,provide);
    }
    internal bool TestRanges {get;set;}
    internal bool ParallelLink=>Port.Wifi||Port.Emulated&&TestRanges;
    readonly SemaphoreSlim prefetch=new SemaphoreSlim(1,1);
    bool? ranges;
    internal bool SupportsRanges(CancellationToken ct){
        if(!ranges.HasValue){
            // Some Toybox builds advertise switches that they reject at runtime.
            // Exercise the actual flags on null streams before using a task file.
            var s=Run(Storage,"if (exec 3<>/dev/null; stat -Lc %i /proc/self/fd/0 <&3 >/dev/null && "+
                "dd iflag=skip_bytes,count_bytes skip=0 count=1 status=none </dev/zero >/dev/null && "+
                "dd conv=notrunc oflag=seek_bytes seek=0 status=none </dev/null >&3) 2>/dev/null; then echo yes; else echo no; fi",ct);
            ranges=s.Trim()=="yes";
        }
        return ranges.Value;
    }
    internal void Reserve(string path,CancellationToken ct){
        if(!path.Split('/').Any(FileNames.Reserved))throw new IOException("拒绝向非任务文件分段写入");
        Run(path,"set -C; : > "+Q(path),ct);
    }
    internal void Range(string path,Entry owner,long offset,long count,CancellationToken ct,
        Action<byte[],int> sink=null,Action<Action<byte[],int>> source=null){
        if(owner.Path!=path||owner.Folder||owner.Blocked||offset<0||count<=0||(sink==null)==(source==null))
            throw new InvalidDataException("无效的文件区间");
        string file=Q(path);
        if(source!=null&&!path.Split('/').Any(FileNames.Reserved))throw new IOException("仅允许写入临时目录");
        // Open once. Check the inode on the open descriptor, then use that same
        // descriptor for dd. Never truncate or reopen a path after validation.
        var guard="[ -f "+file+" ] || exit 94; exec 3"+(source==null?"<":"<>")+file+"; "+
            "[ \"$(stat -Lc %i /proc/self/fd/0 <&3)\" = "+Q(owner.Identity)+" ] || exit 94; ";
        string command=source==null?
            "dd iflag=skip_bytes,count_bytes skip="+offset+" count="+count+" <&3":
            "dd conv=notrunc oflag=seek_bytes seek="+offset+" >&3";
        Run(path,guard+command+" bs=262144 status=none",ct,30000,sink,source);
    }
    // Cloud Files requires ordered delivery for the streaming digest. Keep a
    // bounded ring of four in-flight windows, independent of the file's size.
    internal void ReadOrdered(Entry item,Action<byte[],int> receive,CancellationToken ct){
        if(item.Size<(128L<<20)||!ParallelLink||!SupportsRanges(ct)||!prefetch.Wait(0,ct)){
            Read(item.Path,receive,ct);return;
        }
        try{
            const int block=8<<20,lanes=4;
            var windows=new byte[lanes][];
            var tasks=new Task<int>[lanes];
            using(var stop=CancellationTokenSource.CreateLinkedTokenSource(ct)){
                var token=stop.Token;
                Func<int,long,Task<int>> load=(index,start)=>Task.Run(()=>{
                    int length=(int)Math.Min(block,item.Size-start);
                    var data=windows[index];
                    int pos=0;
                    Range(item.Path,item,start,length,token,sink:(b,n)=>{
                        token.ThrowIfCancellationRequested();
                        if(n>length-pos)throw new IOException("设备返回的区间过长");
                        Buffer.BlockCopy(b,0,data,pos,n);pos+=n;
                    });
                    if(pos!=length)throw new EndOfStreamException("分段读取不完整");
                    return pos;
                },token);
                try{
                    for(int i=0;i<lanes;i++){
                        windows[i]=new byte[block];
                        tasks[i]=load(i,i*block);
                    }
                    long next=lanes*block;
                    for(int i=0;tasks[i]!=null;i=(i+1)%lanes){
                        int n=tasks[i].GetAwaiter().GetResult();
                        token.ThrowIfCancellationRequested();
                        receive(windows[i],n);
                        tasks[i]=next<item.Size?load(i,next):null;
                        next+=block;
                    }
                }finally{
                    stop.Cancel();
                    foreach(var task in tasks)try{task?.GetAwaiter().GetResult();}catch{}
                }
            }
        }finally{prefetch.Release();}
    }
    internal void Assemble(string[] pieces,string target,long length,CancellationToken ct){
        if(!target.Split('/').Any(FileNames.Reserved)||pieces.Any(p=>Parent(p)!=Parent(target)))throw new IOException("非法分片位置");
        var command=string.Concat(pieces.Select(CheckPath))+"set -C; cat "+string.Join(" ",pieces.Select(Q))+" > "+Q(target);
        Run(target,command,ct,(int)Math.Min(3600000,30000+length/4096));
    }
    public override string Hash(string path,long length,CancellationToken ct){
        var digest=Run(path,"sha256sum < "+Q(path),ct,(int)Math.Min(3600000,30000+length/4096)).Split(' ')[0];
        if(!Regex.IsMatch(digest,"^[a-fA-F0-9]{64}$"))throw new IOException("设备未返回有效的 SHA-256");
        return digest.ToLowerInvariant();
    }
    internal override void RemoveOwned(string path,bool folder,CancellationToken ct){
        if(!path.Split('/').Any(FileNames.Reserved))throw new IOException("拒绝清理非任务路径");
        Run(path,(folder?"rmdir ":"rm ")+Q(path),ct);
    }
}
}
