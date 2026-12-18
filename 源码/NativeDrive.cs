using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Collections.Concurrent;
using Microsoft.Win32.SafeHandles;
namespace DroidDesk {
// Cloud Files API is a local NTFS placeholder mechanism here. The only backing store
// is the specific ADB endpoint. No account, network listener or additional driver.
internal sealed partial class NativeDrive : IDisposable {
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct Registration {
        public int Size;
        public string Name,Version;
        public IntPtr RootId;
        public int RootLength;
        public IntPtr FileId;
        public int FileLength;
        public Guid Provider;
    }
    [StructLayout(LayoutKind.Sequential)] struct Policies {
        public int Size,Hydration,Population,Tracking,Hardlink,Management;
    }
    [StructLayout(LayoutKind.Sequential)] struct CallbackInfo {
        public int Size; public long Connection;
        public IntPtr Context,Volume,Dos;
        public int Serial;public long RootFile;
        public IntPtr RootIdentity;public int RootIdLength;
        public long Id,Length;
        public IntPtr Identity;public int IdentityLength;
        public IntPtr Normalized;
        public long Key;
        public byte Priority;
        public IntPtr Correlation,Process;
        public long Request;
    }
    [StructLayout(LayoutKind.Sequential)] struct Handler {
        public int Type;
        public IntPtr Callback;
    }
    [StructLayout(LayoutKind.Sequential)] struct Operation {
        public int Size,Type;
        public long Connection,Key;
        public IntPtr Correlation,SyncStatus;
        public long Request;
    }
    [StructLayout(LayoutKind.Explicit,Size=40)] struct Args {
        [FieldOffset(0)] public int Size;
        [FieldOffset(8)] public int Flags;
        [FieldOffset(12)] public int Status;
        [FieldOffset(16)] public IntPtr Buffer;
        [FieldOffset(24)] public long Offset;
        [FieldOffset(32)] public long Length;
        [FieldOffset(16)] public long Total;
        [FieldOffset(24)] public IntPtr Items;
        [FieldOffset(32)] public int Count;
        [FieldOffset(36)] public int Processed;
    }
    [StructLayout(LayoutKind.Sequential)] struct Placeholder {
        public IntPtr Name;
        public long Created,Read,Modified,Change;
        public int Attributes;
        public long Size;
        public IntPtr Identity;
        public int Length,Flags,Result;
        public long Usn;
    }
    [DllImport("CldApi.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int CfCreatePlaceholders(string path,IntPtr placeholders,int count,int flags,out int processed);
    delegate void Callback(ref CallbackInfo info,IntPtr parameters);
    [DllImport("CldApi.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int CfRegisterSyncRoot(string path,ref Registration registration,ref Policies policies,int flags);
    [DllImport("CldApi.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int CfConnectSyncRoot(string path,[In] Handler[] callbacks,IntPtr context,int flags,out long connection);
    [DllImport("CldApi.dll")] static extern int CfExecute(ref Operation operation,ref Args args);
    [DllImport("CldApi.dll")] static extern int CfDisconnectSyncRoot(long key);
    [DllImport("CldApi.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int CfUnregisterSyncRoot(string path);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool DefineDosDevice(int flags,string name,string path);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafeFileHandle CreateFile(string name,int access,int share,IntPtr security,int open,int flags,IntPtr template);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetFileInformationByHandleEx(SafeFileHandle file,int cls,out long tag,int n);
    [DllImport("CldApi.dll")] static extern int CfGetPlaceholderStateFromAttributeTag(uint attrs,uint tag);

    readonly CancellationTokenSource stop=new CancellationTokenSource();
    readonly AdbFileEndpoint ep;
    readonly Callback data,list;
    readonly ConcurrentDictionary<string,Entry> known=new ConcurrentDictionary<string,Entry>(StringComparer.OrdinalIgnoreCase);
    readonly object gate=new object();
    long key;
    bool registered,connected;
    internal Action<string> Trace {get;set;}
    public readonly string Root,Cache;
    public string Letter {get;private set;}
    public TransferJob Writing;
    public volatile string Last="准备映射…";
    public NativeDrive(AdbFileEndpoint device,string root,string stage=null){
        ep=device;Root=root;
        Cache=Path.Combine(stage??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AndroidDesk","Mounts"),Guid.NewGuid().ToString("N"));
        data=Fetch;list=Populate;
    }
    static void Ok(int hr){if(hr<0)Marshal.ThrowExceptionForHR(hr);}
    public void Start(){
        var ct=stop.Token;
        var root=ep.Require(Root,ct);
        if(!root.Folder||IntPtr.Size!=8)throw new IOException("需要 64 位 Windows 和设备目录");
        lock(gate){
            ct.ThrowIfCancellationRequested();
            Directory.CreateDirectory(Cache);
            var reg=new Registration{Size=Marshal.SizeOf(typeof(Registration)),Name=ProductInfo.Name,Version=ProductInfo.Version,
                Provider=new Guid("b0648c77-4930-4862-a29c-e0a68d85af03")};
            var pol=new Policies{Size=24,Hydration=2,Population=2,Tracking=0x100};
            Ok(CfRegisterSyncRoot(Cache,ref reg,ref pol,2));registered=true;
            known[Cache]=root;
            var callbacks=new[]{new Handler{Type=0,Callback=Marshal.GetFunctionPointerForDelegate(data)},
                new Handler{Type=3,Callback=Marshal.GetFunctionPointerForDelegate(list)},new Handler{Type=-1}};
            Ok(CfConnectSyncRoot(Cache,callbacks,IntPtr.Zero,4,out key));connected=true;
            Fill(Cache,null);
            Watch();
            for(char c='Z';c>='G';c--){
                var name=c+":";
                if(Environment.GetLogicalDrives().Contains(name+"\\"))continue;
                if(DefineDosDevice(0,name,Cache)){Letter=name;break;}
            }
            if(Letter==null)throw new IOException("没有可用的盘符");
            Last="已映射 · 关闭文件后自动写回";
        }
    }
    static Operation Op(CallbackInfo info,int type)=>new Operation{Size=Marshal.SizeOf(typeof(Operation)),Type=type,Connection=info.Connection,
        Key=info.Key,Request=info.Request,Correlation=info.Correlation};
    string Local(CallbackInfo info){
        var path=Marshal.PtrToStringUni(info.Dos)+Marshal.PtrToStringUni(info.Normalized);
        
        if(!path.Equals(Cache,StringComparison.OrdinalIgnoreCase)&&!path.StartsWith(Cache+"\\",StringComparison.OrdinalIgnoreCase))throw new IOException("挂载路径异常");
        return path;
    }
    void Populate(ref CallbackInfo info,IntPtr parameters){
        try{Fill(Local(info),Op(info,4));}catch(Exception ex){Trace?.Invoke(ex.ToString());}
    }
    void Fill(string path,Operation? call){
        var op=call.GetValueOrDefault();
        var args=new Args{Size=40,Flags=2};
        var allocations=new List<IntPtr>();
        try{

            var remote=known[path];
            var entries=ep.List(remote.Path,stop.Token);
            var list=new List<Entry>();
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var e in entries){
                if(e.Blocked||FileNames.Reserved(e.Name))continue;
                try{FileNames.Validate(e.Name,true);}catch{Last="部分名称不适用于 Windows，请在双栏内改名";continue;}
                if(!names.Add(e.Name))throw new IOException("存在大小写冲突");
                list.Add(e);
            }
            var size=Marshal.SizeOf(typeof(Placeholder));
            args.Count=list.Count;args.Total=list.Count;
            if(list.Count>0){args.Items=Marshal.AllocHGlobal(checked(size*list.Count));allocations.Add(args.Items);}
            for(int i=0;i<list.Count;i++){
                var e=list[i];var time=e.Changed.ToFileTimeUtc();
                var name=Marshal.StringToHGlobalUni(e.Name);allocations.Add(name);
                var record=new Placeholder{Name=name,Created=time,Read=time,Modified=time,Change=time,Attributes=e.Folder?16:128,
                    Size=e.Size,Identity=name,Length=e.Name.Length*2,Flags=2};
                known[Path.Combine(path,e.Name)]=e;
                Marshal.StructureToPtr(record,args.Items+i*size,false);
            }
            if(call.HasValue)Ok(CfExecute(ref op,ref args));
            else if(args.Count>0)Ok(CfCreatePlaceholders(path,args.Items,args.Count,1,out args.Processed));
            Trace?.Invoke("populated "+args.Processed+"/"+args.Total);
        }catch(Exception ex){
            Last=ex.Message;Trace?.Invoke("list "+ex);
            if(!call.HasValue)throw;
            args=new Args{Size=40,Status=unchecked((int)0xC000CF00)};CfExecute(ref op,ref args);
        }finally{foreach(var p in allocations)Marshal.FreeHGlobal(p);}
    }
    void Fetch(ref CallbackInfo info,IntPtr parameters){
        var op=Op(info,0);
        var args=new Args{Size=40,Offset=Marshal.ReadInt64(parameters,16),Length=Marshal.ReadInt64(parameters,24)};
        long offset=0;
        try{
            var ct=stop.Token;
            var path=Local(info);
            var e=known[path];
            if(!e.Same(ep.Get(e.Path,ct)))throw new IOException("设备文件已变化，请重新挂载");
            Last="读取 · "+e.Name;
            // CF_HYDRATION_POLICY_FULL requests the whole file. Keep offsets 64-bit.
            if(args.Offset!=0||args.Length!=e.Size)throw new IOException("文件已部分读取，请重新挂载");
            var buffer=new byte[1024*1024];int filled=0;
            using(var hash=new System.Security.Cryptography.SHA256Cng()){
                var pin=GCHandle.Alloc(buffer,GCHandleType.Pinned);
                try{
                    args.Buffer=pin.AddrOfPinnedObject();
                    ep.ReadOrdered(e,(b,n)=>{
                        hash.TransformBlock(b,0,n,null,0);
                        int start=0;
                        while(start<n){
                            var copy=Math.Min(n-start,buffer.Length-filled);
                            Buffer.BlockCopy(b,start,buffer,filled,copy);filled+=copy;start+=copy;
                            if(filled==buffer.Length&&offset+filled<e.Size){
                                args.Offset=offset;args.Length=filled;Ok(CfExecute(ref op,ref args));
                                offset+=filled;filled=0;
                                Last="读取 · "+FileNames.Units(offset)+" / "+FileNames.Units(e.Size);
                            }
                            if(offset+filled>e.Size||filled==buffer.Length&&start<n)throw new IOException("长度发生变化");
                        }
                    },ct);
                    hash.TransformFinalBlock(new byte[0],0,0);
                    if(offset+filled!=e.Size||!e.Same(ep.Get(e.Path,ct))||FileNames.Hex(hash.Hash)!=ep.Hash(e.Path,e.Size,ct))
                        throw new IOException("读取校验失败");
                    args.Offset=offset;args.Length=filled;Ok(CfExecute(ref op,ref args));
                    Last="校验通过 · "+e.Name;
                    Trace?.Invoke("read "+e.Size);
                }finally{pin.Free();}
            }
        }catch(Exception ex){
            Last=ex.Message;Trace?.Invoke("read "+ex);
            args=new Args{Size=40,Offset=offset,Length=Math.Max(1,info.Length-offset),Status=unchecked((int)0xC000CF00)};
            CfExecute(ref op,ref args);
        }
    }
    static bool PlaceholderState(string path,out bool clean){
        clean=false;
        using(var h=CreateFile(path,0,7,IntPtr.Zero,3,0x02200000,IntPtr.Zero)){
            if(h.IsInvalid||!GetFileInformationByHandleEx(h,9,out long attrs,8))return false;
            var tag=(uint)(attrs>>32);
            if((tag&0xffff0fff)!=0x9000001a)return false;
            int state=CfGetPlaceholderStateFromAttributeTag((uint)attrs,tag);
            clean=(state&8)!=0;
            return true;
        }
    }
    public void Dispose(){
        stop.Cancel();
        if(Busy)NeedsReview=true;
        lock(gate){
            if(Letter!=null){
                if(!DefineDosDevice(6,Letter,Cache)){NeedsReview=true;Last="请核对盘符卸载状态";}
                Letter=null;
            }
            if(watcher!=null){watcher.Dispose();watcher=null;}
            if(connected){CfDisconnectSyncRoot(key);connected=false;}
            if(registered){if(CfUnregisterSyncRoot(Cache)<0)NeedsReview=true;registered=false;}
        }
        GC.KeepAlive(data);GC.KeepAlive(list);
    }
}
}
