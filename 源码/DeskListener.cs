// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;

namespace DroidDesk {
internal sealed class DeskListener : IDisposable {
    const string Dll="AndroidDesk.Host.dll";
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory|DllImportSearchPath.System32)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, ExactSpelling=true)]
    static extern int DeskListenV1([MarshalAs(UnmanagedType.LPWStr)] string dir,string address,string name);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, ExactSpelling=true)]
    static extern void DeskStopV1();
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory|DllImportSearchPath.System32)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, ExactSpelling=true)]
    static extern void DeskArmV1(int enable);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, ExactSpelling=true)]
    static extern int DeskShareV1(string client,int enable);
    public bool Share(string id,bool enable){return Port>0&&DeskShareV1(id,enable?1:0)==1;}
    public void EncodeNextFrame(bool enable){if(Port>0)DeskArmV1(enable?1:0);}
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, ExactSpelling=true)]
    static extern int DeskPollV1(StringBuilder dst,int size);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, ExactSpelling=true)]
    static extern int DeskDecideV1(string id,string pin,int action);

    public sealed class Client {
        public string name {get;set;}
        public string uuid {get;set;}
        public override string ToString(){return name;}
    }
    public sealed class Request {
        public string step {get;set;}
        public int width {get;set;}
        public int height {get;set;}
        public int fps {get;set;}
        public int kbps {get;set;}
        public int budget {get;set;}
        public int frameBytes {get;set;}
        public int packetSize {get;set;}
        public int dataCount {get;set;}
        public int parityCount {get;set;}
        public bool recovered {get;set;}
        public int fec {get;set;}
        public int sdk {get;set;}
        public int format {get;set;}
        public int maximum {get;set;}
        public bool encrypted {get;set;}
        public string Describe(){
            if(step=="RTSP_ERROR")return "串流监听中断，请停止连接后重试。";
            var target=width+" × "+height+"   ·   "+fps+" fps";
            if(step=="launch")return "收到启动请求    "+target+"。等待串流参数。";
            var codec=format==0?"H.264":format==1?"HEVC":format==2?"AV1":"其他格式";
            var result=frameBytes>0?"本机已试编 1 帧    ·    "+frameBytes+" 字节，未发送":
                frameBytes==-14?"试编需要请求尺寸与主屏一致":
                frameBytes==-22?"试编后分包或本机纠错校验失败":
                frameBytes==-20?"主屏未更新，请切换窗口后重试":
                frameBytes==-21?"画面亮度单一，请检查主屏内容后重试":
                frameBytes<0?"试编失败 ("+frameBytes+")，请检查显示器及显卡状态":"未传输画面";
            if(frameBytes>0)result+=Environment.NewLine+
                "数据 "+dataCount+" 片  ·  纠错 "+parityCount+" 片  ·  "+(recovered?"本机丢一片后校验一致":"无冗余，未做丢片测试");
            return "收到"+(encrypted?"加密":"")+"请求    "+target+"   ·   "+kbps+" Kbps"+Environment.NewLine+
                codec+"  ·  初始 FEC "+fec+"%  ·  编码预算 "+budget+" Kbps"+Environment.NewLine+
                (sdk>0?"NVENC "+sdk+"    ·    "+result:"编码器未就绪 ("+sdk+")，请检查显卡与画质设置。");
        }
    }
    public sealed class Media {
        public bool running {get;set;}
        public bool play {get;set;}
        public bool auth {get;set;}
        public long frames {get;set;}
        public long sent {get;set;}
        public long bytes {get;set;}
        public long elapsed {get;set;}
        public long opus {get;set;}
        public long signal {get;set;}
        public long inputs {get;set;}
        public int kbps {get;set;}
        public int fault {get;set;}
        public long drops {get;set;}
        public long pings {get;set;}
        public int reason {get;set;}
        public string Describe(){
            if(!running&&sent==0)return "未能发送画面   ·   "+(fault!=0?"组件异常 "+fault:
                !play?"播放请求未到达":!auth?"未收到加密控制包":reason==5?"声音采集未就绪":"请核对主屏分辨率和局域网连接");
            var rate=elapsed>=1000?(sent*1000.0/elapsed).ToString("F1")+" fps":"统计中";
            if(!running)return "共享已结束   ·   "+sent+" 帧   ·   "+(elapsed/1000)+" 秒   ·   平均发送 "+rate;
            if(!play||!auth)return "正在建立加密通道，请稍候…";
            if(sent==0)return "等待媒体通道   ·   已编码 "+frames+" 帧";
            return "平均发送 "+rate+"   ·   近 2 秒 "+(kbps/1000.0).ToString("F1")+" Mbps"+
                "   ·   "+(signal>0?"已采集声音":opus>0?"当前静音":"等待系统声音");
        }
    }
    public sealed class Snapshot {
        public string grant {get;set;}
        public Media media {get;set;}
        public Request metrics {get;set;}
        public string name {get;set;}
        public string request {get;set;}
        public bool armed {get;set;}
        public bool discoverable {get;set;}
        public Client[] clients {get;set;}
    }
    public readonly string Address;
    public int Port {get; private set;}
    readonly object gate=new object();
    // All installations share the same LAN identity. Earlier panels held this name for their lifetime.
    System.Threading.Mutex hostLease;
    bool closed;
    public DeskListener(string address){Address=address;}
    public void Start(){
        lock(gate){
            if(closed)return;
            bool acquired;
            hostLease=new System.Threading.Mutex(false,@"Local\AndroidDesk-C42DF3E2-Link",out acquired);
            if(!acquired)throw new InvalidOperationException("请在已打开的协同版本中管理局域网连接。此窗口仍可使用设备管理、投屏和文件管理。");
            var dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AndroidDesk","LanHost");
            var result=DeskListenV1(dir,Address,Environment.MachineName);
            if(result<=0) throw new InvalidOperationException(result==-3?"无法监听，请检查所选网卡及端口占用":"无法加载本机身份，请检查账户与数据目录");
            Port=result;
        }
    }
    public Snapshot Read(){
        var buf=new StringBuilder(262144);
        if(DeskPollV1(buf,buf.Capacity)!=0)throw new InvalidOperationException("监听已中断，请重新开启");
        var snapshot=new JavaScriptSerializer().Deserialize<Snapshot>(buf.ToString());
        if(snapshot.media!=null&&snapshot.media.running&&Environment.GetEnvironmentVariable("ANDROIDDESK_MEDIA_TRACE")=="1"){
            try{
                var path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"media.jsonl");
                File.AppendAllText(path,new JavaScriptSerializer().Serialize(new {
                    at=DateTime.UtcNow.ToString("O"),snapshot.media,snapshot.metrics
                })+Environment.NewLine);
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        return snapshot;
    }
    public bool Decide(string id,string pin,int action){return DeskDecideV1(id,pin,action)==1;}
    public void Dispose(){
        lock(gate){
            if(Port>0)DeskStopV1();
            closed=true;Port=0;
            hostLease?.Dispose();hostLease=null;
        }
    }
}
}