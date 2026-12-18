using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Cryptography;
using System.Windows.Controls;
using System.Diagnostics;
namespace DroidDesk {
internal sealed class ComponentInstall {
    internal const string DdiPage="https://github.com/doronz88/DeveloperDiskImage/tree/a9ae4c1c47105d195d860badf04c0e2a835b99d8/PersonalizedImages";
    internal const string ModelPage="https://github.com/RankFTW/rhi-repo/releases/tag/dlssnr-310.9.16-nvidia";
    const string BaseUrl="https://raw.githubusercontent.com/doronz88/DeveloperDiskImage/a9ae4c1c47105d195d860badf04c0e2a835b99d8/PersonalizedImages/";
    const string ModelUrl="https://github.com/RankFTW/rhi-repo/releases/download/dlssnr-310.9.16-nvidia/nvngx_dlssnr_310.9.16-nvidia.zip";
    const string ModelHash="2bc19bc09a7b89dd44f73e2ac0108fcc586e2154bdd0830f242f4f040e28789f";
    const string ZipHash="5277355f0578d36f2a25413d8c7ff4c6f9966cea5bad714305f23b20173e09f6";
    const string Model="nvngx_dlssnr.dll";
    static readonly string[] Routes={"https://gh-proxy.com/","https://ghproxy.net/",""};
    static readonly string[] Labels={"国内加速 1","国内加速 2","GitHub 直连"};
    internal static readonly string DdiRoot=Path.Combine(AppleCore.Folder,@"tools\ddi-27B52");
    static readonly string NrRoot=Path.Combine(Bridge.Screen,"NR");
    static readonly string Cache=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LinkDesk","Components","v1");
    internal static readonly string[] List={
        "Xcode_iOS_DDI_Cryptex/BuildManifest.plist|804097|537391eb2f37e604fc693f422c1568af97220067853e663391ba3e8258569d6e",
        "Xcode_iOS_DDI_Cryptex/Image.dmg|17239040|500d4139f7963650e6c796d950267ed38909e7d183ad26bba073257529bfe173",
        "Xcode_iOS_DDI_Cryptex/Image.dmg.cryptex_info|428|0180ee20ce5daa7978fe38f24c742361726789ea6af82c3c1d2afc480734a531",
        "Xcode_iOS_DDI_Cryptex/Image.dmg.root_hash|229|5f3281961396be5fe008e11641ffc25c7db24c11d3789ff0c4ff0fa6d47b94ca",
        "Xcode_iOS_DDI_Cryptex/Image.dmg.trustcache|1851|2719aa3f1c99245432512116fb8a56d55ec224c706e545772d4c17c1233ac475",
        "Xcode_iOS_DDI_Personalized/BuildManifest.plist|800656|3c4eee2be4a0a853044dc32dbbd62699302b1dfd317aaf4f1cf36368b7639bb0",
        "Xcode_iOS_DDI_Personalized/Image.dmg|17084416|0de55b0ccde9d5790c9c9f4e1a413225443fce7ea75acb503aca11e7d8156646",
        "Xcode_iOS_DDI_Personalized/Image.dmg.trustcache|1851|f0fb56da2829f69b8aae113584349635738e68d77c82a726ed72040890f16bf4"
    };
    static string Local(string rel)=>rel.Replace("Personalized/Image.dmg.trustcache","Personalized/Image.trustcache").Replace('/','\\');
    internal static bool HasDisk=>List.Length==8&&List.All(row=>{
        var a=row.Split('|');var f=new FileInfo(Path.Combine(DdiRoot,Local(a[0])));return f.Exists&&f.Length==long.Parse(a[1]);
    });
    static bool Correct(string p,long n,string hash){
        if(!File.Exists(p)||new FileInfo(p).Length!=n)return false;
        using(var stream=File.OpenRead(p))using(var sha=SHA256.Create())
            return String.Equals(BitConverter.ToString(sha.ComputeHash(stream)).Replace("-",""),hash,StringComparison.OrdinalIgnoreCase);
    }
    readonly CancellationToken token;
    readonly Action<string> status;
    public ComponentInstall(CancellationToken token,Action<string> status){this.token=token;this.status=status;}
    const int Chunk=1024*1024;
    int route;
    void Fetch(string url,string path,long start,long end,long total,int via){
        token.ThrowIfCancellationRequested();
        var q=WebRequest.CreateHttp(Routes[via]+url);
        q.AllowAutoRedirect=true;
        q.UserAgent=ProductInfo.UserAgent;q.Timeout=20000;q.ReadWriteTimeout=23000;
        q.ServicePoint.ConnectionLimit=Math.Max(12,q.ServicePoint.ConnectionLimit);
        q.MaximumAutomaticRedirections=6;
        if(start!=0||end!=total-1)q.AddRange(start,end);
        using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(token)){
        deadline.CancelAfter(55000);
        using(deadline.Token.Register(q.Abort))
        using(var r=(HttpWebResponse)q.GetResponse()){
            long left=end-start+1;
            if(r.ResponseUri.Scheme!="https"||(r.ContentLength>=0&&r.ContentLength!=left)||
               (r.StatusCode==HttpStatusCode.PartialContent?r.Headers["Content-Range"]!="bytes "+start+"-"+end+"/"+total:
                r.StatusCode!=HttpStatusCode.OK||left!=total))throw new InvalidDataException("下载区间错误");
            using(var src=r.GetResponseStream())using(var dst=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                byte[] buf=new byte[65536];
                while(left>0){
                    token.ThrowIfCancellationRequested();
                    int got=src.Read(buf,0,(int)Math.Min(buf.Length,left));
                    if(got==0)throw new EndOfStreamException();
                    dst.Write(buf,0,got);left-=got;
                }
            }
        }
        }
    }
    string Download(string url,long n,string hash,string name){
        Directory.CreateDirectory(Cache);
        var final=Path.Combine(Cache,hash);
        if(Correct(final,n,hash))return final;
        int count=(int)((n+Chunk-1)/Chunk);
        status(name+" · 准备下载");
        string Part(int i)=>final+"."+i+".part";
        for(int pass=0;pass<2;pass++){
            long done=0;int last=-1;
            Parallel.For(0,count,new ParallelOptions{CancellationToken=token,MaxDegreeOfParallelism=10},(i,state)=>{
                if(state.ShouldExitCurrentIteration)return;
                long start=(long)i*Chunk,end=Math.Min(n,start+Chunk)-1;
                var part=Part(i);int source=Volatile.Read(ref route);
                if(!File.Exists(part)||new FileInfo(part).Length!=end-start+1){
                    for(int k=0;k<7;k++){
                        token.ThrowIfCancellationRequested();
                        int via=pass==1?2:(source+k)%Routes.Length;
                        string tmp=part+Guid.NewGuid().ToString("N");
                        try{
                            Fetch(url,tmp,start,end,n,via);
                            if(File.Exists(part))File.Delete(part);
                            File.Move(tmp,part);source=via;Interlocked.Exchange(ref route,via);break;
                        }catch(Exception ex)when(ex is WebException||ex is IOException||ex is InvalidDataException||ex is ObjectDisposedException){
                            token.ThrowIfCancellationRequested();
                            if(k==6)throw new IOException("线路暂时不可用，点击重试可续传",ex);
                            status(name+" · 正在换线");
                        }finally{if(File.Exists(tmp))File.Delete(tmp);}
                    }
                }
                lock(this){
                    done+=end-start+1;int percent=(int)(100*done/n);
                    if(percent!=last){last=percent;status(name+" "+percent+"% · "+Labels[source]);}
                }
            });
            token.ThrowIfCancellationRequested();
            status(name+" · 校验中");
            var assembling=final+".assembling";
            if(File.Exists(assembling))File.Delete(assembling);
            using(var dst=File.Open(assembling,FileMode.CreateNew,FileAccess.Write)){
                for(int i=0;i<count;i++)using(var src=File.OpenRead(Part(i)))src.CopyTo(dst);
            }
            bool valid=Correct(assembling,n,hash);
            for(int i=0;i<count;i++)File.Delete(Part(i));
            if(valid){
                if(File.Exists(final))File.Delete(final);
                File.Move(assembling,final);return final;
            }
            File.Delete(assembling);
        }
        throw new InvalidDataException("下载校验失败，未安装");
    }
    void Apply(string src,string target,long size,string sha){
        token.ThrowIfCancellationRequested();
        if(Correct(target,size,sha))return;
        Directory.CreateDirectory(Path.GetDirectoryName(target));
        string tmp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            File.Copy(src,tmp,false);
            if(!Correct(tmp,size,sha))throw new InvalidDataException("文件校验失败");
            if(File.Exists(target))File.Replace(tmp,target,null);else File.Move(tmp,target);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    internal void Disks(){
        if(List.Length!=8)throw new InvalidDataException("缺少映像清单");
        int index=0;
        var pending=new System.Collections.Generic.List<Action>();
        foreach(var row in List){
            var a=row.Split('|');long n=long.Parse(a[1]);string dst=Path.Combine(DdiRoot,Local(a[0]));
            token.ThrowIfCancellationRequested();index++;
            if(Correct(dst,n,a[2]))continue;
            var src=Download(BaseUrl+a[0],n,a[2],"苹果 "+index+"/8");
            pending.Add(()=>Apply(src,dst,n,a[2]));
        }
        token.ThrowIfCancellationRequested();
        foreach(var apply in pending)apply();
    }
    internal void Neural(){
        string dst=Path.Combine(NrRoot,Model);
        if(!Correct(Path.Combine(NrRoot,"nvngx.dll_dlssnr.dll"),115712,"18da64c387da20bbf9f1d7496cf0a73469dacb1f9ca96d7f5d8160b1f3c1e955")||!File.Exists(Path.Combine(Bridge.Screen,"LinkDesk.NR.dll")))throw new IOException("请完整解压 Windows 包");
        if(Correct(dst,266424944,ModelHash))return;
        string zip=Download(ModelUrl,184678049,ZipHash,"DLSS-NR");
        status("正在安装 DLSS-NR");
        string tmp=Path.Combine(Cache,Guid.NewGuid().ToString("N"));
        try{
            using(var archive=new ZipArchive(File.OpenRead(zip),ZipArchiveMode.Read)){
                var entry=archive.GetEntry(Model);
                if(entry==null||entry.Length!=266424944)throw new InvalidDataException("模型文件不匹配");
                using(var input=entry.Open())using(var output=File.Open(tmp,FileMode.CreateNew,FileAccess.Write))input.CopyTo(output);
            }
            Apply(tmp,dst,266424944,ModelHash);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    internal void Run(bool keyboard){
        Directory.CreateDirectory(Cache);
        using(var guard=File.Open(Path.Combine(Cache,keyboard?"ddi.lock":"nr.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)){
            if(keyboard)Disks();else Neural();
        }
    }
}
internal partial class Desk {
    CancellationTokenSource componentJob,keyboardJob;
    void SetupComponents(){
        On("GetExtras",()=>InstallComponent(false));
        On("GetNeuralExtras",()=>InstallComponent(false));
        On("GetAppleExtras",()=>InstallComponent(true));
        On("AppleSource",()=>Process.Start(ComponentInstall.DdiPage));
        On("ModelSource",()=>Process.Start(ComponentInstall.ModelPage));
        Window.Closed+=(s,e)=>{componentJob?.Cancel();keyboardJob?.Cancel();};
        RenderComponent(false,null);RenderComponent(true,null);
    }
    void RenderComponent(bool keyboard,string note){
        bool ready=keyboard?Cable!=null&&keyboardVerified==Cable.Key:ImeRelay.NeuralReady;
        bool running=(keyboard?keyboardJob:componentJob)!=null;
        string action=running?"取消":note!=null?"重试安装":ready?(keyboard?"键鼠已验证":"已安装"):keyboard?"一键安装键鼠驱动":"一键安装";
        foreach(var key in keyboard?new[]{"GetAppleExtras"}:new[]{"GetExtras","GetNeuralExtras"}){
            Btn(key).Content=action;
            Btn(key).ToolTip=note??(ready?"点击校验并修复组件":keyboard?"下载和校验 Apple 开发者映像 27B52，仅用于键鼠控制":"下载并校验 DLSS-NR 模型，支持断点续传");
        }
        if(keyboard){
            Set("AppleInstallInfo",note??(ready?"当前设备已通过 USB 触控和键盘验证。":ComponentInstall.HasDisk?"电脑已缓存映像，点击安装以连接并验证所选设备。":"本机下载约 34 MiB，随后为所选设备准备并验证键鼠。"));
            LockCable();
        }else{
            Set("ExtrasLabel",running?note:ready?"DLSS-NR 已就绪":note!=null?"下载暂停 · 可续传":"DLSS-NR 增强");
            Set("NeuralInstallInfo",note??(ready?"DLSS-NR 已就绪。":"自动选择加速线路，约 176 MiB。"));
        }
    }
    async void InstallComponent(bool keyboard){
        var current=keyboard?keyboardJob:componentJob;
        if(current!=null){current.Cancel();return;}
        var device=keyboard?Cable:null;
        if(keyboard&&(device==null||checkingCable||installingCable))return;
        if(keyboard){keyboardVerified=null;Set("KeyboardStatus","正在为 "+device+" 准备键鼠…");}
        var job=new CancellationTokenSource();
        if(keyboard)keyboardJob=job;else componentJob=job;
        string error=null;
        RenderComponent(keyboard,"正在检查组件…");
        IProgress<string> progress=new Progress<string>(s=>{if((keyboard?keyboardJob:componentJob)==job)RenderComponent(keyboard,s);});
        try{
            await Task.Run(()=>new ComponentInstall(job.Token,progress.Report).Run(keyboard));
            if(keyboard){
                RenderComponent(true,"请保持设备解锁，正在连接设备并验证键鼠…");
                await VerifyCableKeyboard(device,job.Token);
                keyboardVerified=device.Key;
                Set("KeyboardStatus",device+" · USB 键鼠已就绪。请在设备页开启控制。");
            }
        }
        catch(OperationCanceledException){error="下载已取消，点击重试可继续。";}
        catch(Exception ex){
            var cause=ex is AggregateException a?a.Flatten().InnerExceptions[0]:ex;
            error=cause.Message;
        }
        finally{if(keyboard)keyboardJob=null;else componentJob=null;job.Dispose();}
        RenderComponent(keyboard,error);
        if(!keyboard&&ImeRelay.NeuralReady)Set("NeuralHelp","模型已就绪。勾选后保存，重开投屏生效。");
        Tell(error??(keyboard?"键鼠组件已就绪，请检查设备授权后开启键鼠。":"模型已就绪，请在投屏设置开启 DLSS-NR。"),error!=null);
        if(keyboard&&error!=null)Set("KeyboardStatus","未完成设备端键鼠验证。");
    }
}
}
