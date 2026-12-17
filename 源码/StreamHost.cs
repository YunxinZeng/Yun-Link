using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Linq;
using System.Net;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Diagnostics;
using Fleck;

namespace DroidDesk {
internal sealed class StreamHost : IDisposable {
    [DllImport("DeskMedia.dll")] static extern int DeskCoreVersion();
    [DllImport("DeskMedia.dll")] static extern int DeskOpenVideoV1(out IntPtr p,int w,int h,int fps,int kbps,int codec,int capture,IntPtr output);
    [DllImport("DeskMedia.dll")] static extern int DeskMetricsV1(IntPtr p,[Out] ulong[] result,int count);
    internal Action<string> Observe;
    internal int ListeningPort=>server.Port;
    void Trace(string s){Debug.WriteLine(s);Observe?.Invoke(s);}
    [DllImport("DeskMedia.dll")] static extern int BeginVideo(out IntPtr p,int width,int height,int fps,int bitrate);
    [DllImport("DeskMedia.dll")] static extern int VideoEngine(IntPtr p);
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);
    [DllImport("DeskMedia.dll")] static extern int BeginAudio(out IntPtr p);
    [DllImport("DeskMedia.dll")] static extern int ReadMedia(IntPtr p,int audio,byte[] data,int max);
    [DllImport("DeskMedia.dll")] static extern int EndMedia(IntPtr p,int audio);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x,int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags,uint x,uint y,uint data,UIntPtr extra);
    readonly CancellationTokenSource stop=new CancellationTokenSource();
    readonly object gate=new object();
    readonly Port device;
    readonly IPAddress address;
    readonly bool lan;
    public string Code{get;private set;}
    public bool IsLan=>lan;
    public bool Connected=>video!=null;
    public string[] Library=new string[0];
    public Action<int> RequestGame;
    public volatile bool BlockInput;
    volatile TouchChannel channel;
    bool warned;
    public void ReleaseInput(){channel?.Reset();}
    long lastGameRequest;
    readonly int sw,sh,capWidth,capFps;
    int w,h,fps,mbps,kbps;
    volatile string measured="";
    public StreamQuality Quality=new StreamQuality();
    readonly bool sound,control;
    WebSocketServer server;
    X509Certificate2 cert;
    RSA key;
    IWebSocketConnection video,audio;
    string ticket;
    int port;
    int disposed;
    volatile string status="正在准备串流…";
    volatile string audioState="";
    public volatile int Frames,Rendered,AudioPackets,Clicks;
    public volatile string ClientStats="";
    volatile int rate;
    public bool Finished=>stop.IsCancellationRequested;
    public string Summary=>status+(Frames==0?"":"   ·   "+w+" × "+h+"   ·   "+rate+" / "+fps+" FPS  ·  目标 "+(kbps/1000.0)+" Mbps"+measured+audioState);
    public string Metrics=>ClientStats.Length>0?ClientStats:"AndroidDesk   ·   TLS 加密   ·   "+(control?"触控已允许":"仅观看");
    public Port Device=>device;
    public StreamHost(Port device,int width,int fps,bool sound,bool control,IPAddress address=null){
        this.address=address??IPAddress.Loopback;
        lan=address!=null;
        if(!lan&&device==null)throw new ArgumentNullException("device");
        this.device=device;this.sound=sound;this.control=control;capWidth=width;capFps=fps;
        sw=GetSystemMetrics(0);sh=GetSystemMetrics(1);

    }
    void Verify(){
        stop.Token.ThrowIfCancellationRequested();
        if(device==null||device.Info.Anonymous||device.Epoch?.Alive!=true||string.IsNullOrEmpty(device.Transport))throw new Disconnected();
        // Confirm the current boot on the pinned transport before authorizing a new session.
        new AdbFileEndpoint(device).Require(AdbFileEndpoint.Storage,stop.Token);
    }
    public void Start(){
        if(device!=null){
        Verify();
        string app="dev.androiddesk.client";
        if(Bridge.Run(device.Pinned+"shell am get-current-user")!="0")throw new IOException("请在设备主用户下连接");
        if(!Bridge.Run(device.Pinned+"shell dumpsys package "+app,12000).Contains("versionName=1.2.2-local"))throw new IOException("请安装支持电脑直连的 AndroidDesk 新版");
        if(!Bridge.Run(device.Pinned+"shell pm path "+app).StartsWith("package:"))
            throw new IOException("请先安装随包提供的 AndroidDesk 客户端");
        }
        key=new RSACng(2048);
        var req=new CertificateRequest("CN=AndroidDesk",key,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        var alt=new SubjectAlternativeNameBuilder();alt.AddIpAddress(address);req.CertificateExtensions.Add(alt.Build());
        // Schannel on .NET Framework cannot open the transient CNG handle returned by CreateSelfSigned.
        using(var generated=req.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5),DateTimeOffset.UtcNow.AddHours(12))){
            var pass=Guid.NewGuid().ToString("N");
            var bytes=generated.Export(X509ContentType.Pfx,pass);
            try{cert=new X509Certificate2(bytes,pass,X509KeyStorageFlags.UserKeySet);}
            finally{Array.Clear(bytes,0,bytes.Length);}
        }
        string pin;
        using(var sha=new SHA256Cng())pin=FileNames.Hex(sha.ComputeHash(cert.RawData));
        lock(gate){
            stop.Token.ThrowIfCancellationRequested();
            server=new WebSocketServer("wss://"+address+":0",false){Certificate=cert,EnabledSslProtocols=SslProtocols.Tls12};
            server.Start(Setup);
        }
        if(lan&&device==null){
            byte[] random=new byte[32];using(var rng=RandomNumberGenerator.Create())rng.GetBytes(random);
            ticket=Convert.ToBase64String(random).TrimEnd('=').Replace('+','-').Replace('/','_');
            Code="AndroidDesk/1:"+address+":"+server.Port+":"+pin+":"+ticket;
            status="请用安卓端扫码  ·  两分钟有效";
            Expire();
            return;
        }
        string response=lan?server.Port.ToString():Bridge.Run(device.Pinned+"reverse --no-rebind tcp:0 tcp:"+server.Port);
        if(!int.TryParse(response,out int assigned)||assigned<1024||assigned>65535)throw new IOException("无法分配临时设备通道");
        if(!lan)port=assigned;
        try{
            Verify();
            var reply=Bridge.Run(device.Pinned+"shell content call --user 0 --uri content://dev.androiddesk.client.invite --method prepare --arg "+assigned+":"+pin+(lan?":"+address:""),12000);
            var t=Regex.Match(reply,@"ticket=([a-zA-Z0-9_-]{43})\b");
            if(!t.Success)t=Regex.Match(reply,@"ticket=([a-zA-Z0-9_-]{43})[}\]]");
            if(!t.Success)throw new IOException("客户端无法接收本次邀请，请确认已安装当前版本并解锁设备");
            ticket=t.Groups[1].Value;
            stop.Token.ThrowIfCancellationRequested();
            status="请在安卓端点击「开始串流」";
            var msg=Bridge.Run(device.Pinned+"shell am start --user current -n dev.androiddesk.client/.MainActivity",10000);
            if(msg.Contains("Error:"))throw new IOException("启动客户端失败");
            Expire();
        }finally{if(Finished)RemoveTunnel();}
    }
#if LOCAL_TEST
    // Local test build only. Use the existing debug invitation provider and a LAN socket.
    // Neither the random ticket nor QR payload is passed to an activity or written to disk.
    internal void ProvisionTest(int transport){
        const string package="dev.androiddesk.client.parity";
        string command="-t "+transport+" shell ";
        if(!Bridge.Run(command+"dumpsys package "+package,15000).Contains("versionName=1.2.2-core.1"))
            throw new InvalidOperationException("client version");
        string pin;
        using(var hash=new SHA256Cng())pin=FileNames.Hex(hash.ComputeHash(cert.RawData));
        var reply=Bridge.Run(command+"content call --user 0 --uri content://"+package+".invite --method prepare --arg "+ListeningPort+":"+pin+":"+address,15000);
        var result=Regex.Match(reply,@"ticket=([a-zA-Z0-9_-]{43})[}\]]");
        if(!result.Success)throw new InvalidOperationException("invitation refused");
        lock(gate){ticket=result.Groups[1].Value;Code=null;}
        Bridge.Run(command+"am start -W --user 0 -n "+package+"/dev.androiddesk.client.MainActivity",12000);
    }
#endif
    void Expire(){
        Task.Run(async ()=>{
            await Task.Delay(TimeSpan.FromMinutes(2));
            if(!Finished&&video==null)Finish("连接邀请已过期");
        });
    }
    void Setup(IWebSocketConnection c){
        c.OnOpen=()=>{
            string path=c.ConnectionInfo.Path;
            var header=c.ConnectionInfo.Headers.FirstOrDefault(x=>x.Key.Equals("X-Desk-Key",StringComparison.OrdinalIgnoreCase)).Value;
            bool ok=false;
            lock(gate){
                if(!Finished&&ticket!=null&&header==ticket&&string.IsNullOrEmpty(c.ConnectionInfo.Origin)){
                    if(path=="/video"&&video==null){video=c;Code=null;ok=true;}
                    if(path=="/audio"&&sound&&audio==null&&video!=null){audio=c;ok=true;}
                }
            }
            if(!ok){c.Close(1008);return;}
            Task.Run(()=>Pump(c,path=="/audio"));
        };
        c.OnMessage=s=>{
            if(c!=video||Finished||s.Length>768)return;
            var stats=Regex.Match(s,@"^stats (\d{1,9}) (\d{1,3}) (\d{1,9})$");
            if(stats.Success){
                Rendered=int.Parse(stats.Groups[1].Value);
                ClientStats="安卓已呈现 "+Rendered+" 帧   ·   "+stats.Groups[2].Value+" FPS   ·   音频 "+stats.Groups[3].Value+" 包";
                return;
            }
            if(s=="bye"){Finish("客户端已退出");return;}
            if(BlockInput||!control||(device!=null&&device.Epoch?.Alive!=true))return;
            if(s=="reset"||s=="mt"||s.StartsWith("mt ")||s.StartsWith("wheel ")||s.StartsWith("btn ")||s.StartsWith("rel ")){
                var input=channel;
                if(input==null)return;
                bool changed=sw!=GetSystemMetrics(0)||sh!=GetSystemMetrics(1);
                if(changed)input.Reset();
                if((changed||!input.Process(s))&&!warned){
                    warned=true;
                    c.Send("touchUnavailable");
                }
                if(BlockInput||Finished)input.Reset();
                return;
            }
            if(s.StartsWith("game ",StringComparison.Ordinal)){
                int index;
                if(!int.TryParse(s.Substring(5),out index)||index<0||index>=Library.Length)return;
                long now=Stopwatch.GetTimestamp();
                if(now-Interlocked.Read(ref lastGameRequest)<Stopwatch.Frequency*3)return;
                Interlocked.Exchange(ref lastGameRequest,now);
                RequestGame?.Invoke(index);
                return;
            }
            var touch=Regex.Match(s,@"^(?:tap|right|move) (\d{1,5}) (\d{1,5})$");
            if(!touch.Success)return;
            int x=int.Parse(touch.Groups[1].Value),y=int.Parse(touch.Groups[2].Value);
            if(x>10000||y>10000||sw!=GetSystemMetrics(0)||sh!=GetSystemMetrics(1))return;
            if(!StreamQuality.Point(sw,sh,w,h,ref x,ref y))return;
            if(SetCursorPos((sw-1)*x/10000,(sh-1)*y/10000)){
                if(s.StartsWith("move "))return;
                bool right=s.StartsWith("right ");
                mouse_event(right?8u:2u,0,0,0,UIntPtr.Zero);mouse_event(right?16u:4u,0,0,0,UIntPtr.Zero);Clicks++;
            }
        };
        c.OnClose=()=>{if(c==video)Finish("串流已断开");};
        c.OnError=ex=>{if(c==video)Finish("串流连接已中断");};
    }
    void Pump(IWebSocketConnection c,bool isAudio){
        IntPtr handle=IntPtr.Zero;
        int a=isAudio?1:0;bool timerSet=false;
        try{
            var ct=stop.Token;
            StreamQuality q=null;
            string format="avc";
            ulong[] counters=new ulong[12];
            if(!isAudio){
                status="正在启动编码器";
                var display=c.ConnectionInfo.Headers.FirstOrDefault(x=>x.Key.Equals("X-Desk-Display",StringComparison.OrdinalIgnoreCase)).Value;
                q=Quality.Resolve(sw,sh,StreamQuality.Refresh(),display,capWidth,capFps);
                w=q.Width;h=q.Height;fps=q.Fps;mbps=q.Mbps;kbps=q.Kbps;
                if(q.Advanced){
                    Trace("received "+display+" resolved "+q.Description);
                    if(q.Codec==4||q.Hdr)throw new NotSupportedException("该会话尚不能传送 PyroWave 或 HDR，请选择 SDR 编码");
                    if(q.Adaptive)Trace("adaptive bitrate requested, transport currently uses fixed target");
                    format=q.Codec==2?"hevc":q.Codec==3?"av1":"avc";
                }
                if(control)lock(gate){
                    if(Finished)return;
                    channel=new TouchChannel(sw,sh,w,h);
                }
            }
            int hr;
            if(isAudio)hr=BeginAudio(out handle);
            else if(q.Advanced){
                if(DeskCoreVersion()!=1)throw new IOException("串流组件版本不匹配");
                hr=DeskOpenVideoV1(out handle,w,h,fps,kbps,Math.Max(0,q.Codec-1),0,IntPtr.Zero);
                // Preserve AndroidDesk's in-process Media Foundation path on non-NVIDIA hosts.
                // Do not relabel an explicitly requested HEVC or AV1 session as H.264.
                if(hr<0&&format=="avc"){
                    Trace("NVENC unavailable hr="+hr.ToString("X8")+" trying local AVC encoder");
                    hr=BeginVideo(out handle,w,h,fps,kbps*1000);
                }
            }else hr=BeginVideo(out handle,w,h,fps,kbps*1000);
            if(hr<0)Marshal.ThrowExceptionForHR(hr);
            if(!isAudio){
                int hw=VideoEngine(handle);
                status=hw==0?"NVENC "+format.ToUpperInvariant():"系统编码 H.264";
                if(hw==0){
                    Marshal.ThrowExceptionForHR(DeskMetricsV1(handle,counters,counters.Length));
                    Trace("DeskMedia sdk="+counters[8]+" capture="+(counters[7]==2?"WGC":"DXGI")+" source="+counters[0]+"x"+counters[1]+
                          " configured="+counters[2]+"x"+counters[3]+" fps="+counters[4]+" kbps="+counters[5]+" codec="+format);
                }else Trace("local Media Foundation AVC, NVENC error="+hw.ToString("X8"));
                c.Send(format+" "+w+" "+h+" "+fps+" "+(sound?1:0)+" "+(control?1:0)+" "+mbps+" "+kbps).GetAwaiter().GetResult();
                if(control&&Library.Length>0)c.Send("games "+Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(string.Join("\n",Library)))).GetAwaiter().GetResult();
                timerSet=timeBeginPeriod(1)==0;
            }
            else audioState="   ·   系统音频";
            byte[] buffer=new byte[isAudio?65536:4194304];
            var clock=Stopwatch.StartNew();long next=0,last=0;int count=0;
            long esBytes=0,esFrames=0,reportTime=0;
            long lastBytes=0,lastFrames=0;
            while(!ct.IsCancellationRequested&&(device==null||device.Epoch.Alive)&&c.IsAvailable){
                if(!isAudio&&(sw!=GetSystemMetrics(0)||sh!=GetSystemMetrics(1)))throw new IOException("显示器发生变化");
                if(!isAudio){
                    long delta=next-clock.ElapsedTicks;
                    int wait=(int)(delta*1000/Stopwatch.Frequency);
                    if(wait>0)Thread.Sleep(wait);
                    next=Math.Max(next+Stopwatch.Frequency/fps,clock.ElapsedTicks);
                }
                int n=ReadMedia(handle,a,buffer,buffer.Length);
                if(n<0)Marshal.ThrowExceptionForHR(n);
                if(!isAudio){
                    if(n>0){esBytes+=n;esFrames++;}
                    long stamp=clock.ElapsedMilliseconds;
                    if(stamp-reportTime>=1000){
                        double seconds=(stamp-reportTime)/1000.0;
                        var actual=(esBytes-lastBytes)*8.0/seconds/1000000;
                        measured="  ·  实测 "+actual.ToString("F2")+" Mbps";
                        Trace(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                            "elapsedMs={0} encodedFrames={1} encodedBytes={2} intervalFps={3:F2} intervalMbps={4:F3} sentFrames={5} androidRendered={6} audioPackets={7}",
                            stamp,esFrames,esBytes,(esFrames-lastFrames)/seconds,actual,Frames,Rendered,AudioPackets));
                        reportTime=stamp;lastBytes=esBytes;lastFrames=esFrames;
                    }
                }
                if(n==0){
                    if(isAudio)Thread.Sleep(4);
                    else if(clock.ElapsedMilliseconds-last>=1000){
                        rate=count;count=0;last=clock.ElapsedMilliseconds;
                    }
                    continue;
                }
                var packet=new byte[n];Buffer.BlockCopy(buffer,0,packet,0,n);
                if(!c.Send(packet).Wait(6000,ct))throw new IOException("传输超时");
                if(isAudio){AudioPackets++;continue;}
                Frames++;count++;
                var now=clock.ElapsedMilliseconds;
                if(now-last>=1000){rate=(int)Math.Round(count*1000.0/(now-last));last=now;count=0;}
            }
        }catch(Exception ex){
            if(!Finished){
                Trace("worker error="+ex.GetType().Name+" hr="+ex.HResult.ToString("X8"));
                if(isAudio)audioState="   ·   音频不可用";
                else Finish(!c.IsAvailable||ex.GetBaseException().Message.Contains("closing")?"客户端已断开":"串流中止 · "+ex.GetBaseException().Message.Short(100));
            }
        }finally{
            if(timerSet)timeEndPeriod(1);
            if(handle!=IntPtr.Zero)EndMedia(handle,a);
            if(!isAudio)Finish("串流已结束");
        }
    }
    void Finish(string reason){
        lock(gate){if(Finished)return;status=reason;stop.Cancel();channel?.Dispose();}
        Task.Run((Action)Dispose);
    }
    void RemoveTunnel(){
        int p=Interlocked.Exchange(ref port,0);
        if(p==0||device.Epoch?.Alive!=true)return;
        try{
            var lines=Bridge.Run(device.Pinned+"reverse --list").Split('\n');
            if(lines.Any(l=>l.Trim().EndsWith(" tcp:"+p+" tcp:"+server.Port,StringComparison.Ordinal)))
                Bridge.Run(device.Pinned+"reverse --remove tcp:"+p);
        }catch{}
    }
    public void Dispose(){
        if(Interlocked.Exchange(ref disposed,1)!=0)return;
        stop.Cancel();ticket=null;Code=null;
        lock(gate){
            channel?.Dispose();
            try{video?.Close();}catch{}try{audio?.Close();}catch{}
            server?.Dispose();cert?.Dispose();key?.Dispose();
        }
        RemoveTunnel();
    }
}
}
