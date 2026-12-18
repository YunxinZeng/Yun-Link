// Yun Link adapter to Mirract v1.8.5 DirectUsbInputBridge, CoreDeviceTouchProtocol
// and its signed-in device service. GPL-3.0-only. The packaged upstream worker owns
// Lockdown, USB/network transport, the Apple HID service, and pasteboard RPC.
using System;
using System.Linq;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Threading;
using System.Web.Script.Serialization;
using System.Windows.Input;
namespace DroidDesk {
internal sealed class ApplePeer {
    public string udid{get;set;}
    public string name{get;set;}
    public string productType{get;set;}
    public string osVersion{get;set;}
    public bool wired{get;set;}
    public string Display=>(String.IsNullOrEmpty(name)?"Apple":name)+" · "+(wired?"USB":"无线")+" · "+FileNames.Badge(udid);
    public override string ToString()=>Display;
}
internal sealed class AppleInput:IDisposable {
    const string Schema="iphoneMirror.touch.v2";
    internal static string Tool=>Path.Combine(AppleCore.Folder,@"tools\iUsbBridge.exe");
    static string Hash(string path){
        using(var file=File.OpenRead(path))using(var hash=SHA256.Create())
            return BitConverter.ToString(hash.ComputeHash(file)).Replace("-","");
    }
    public static bool Valid(string id)=>Regex.IsMatch(id??"", @"\A(?:[a-fA-F0-9]{8}-?[a-fA-F0-9]{16}|[a-fA-F0-9]{40})\z");
    static string Identity(string id)=>id.Replace("-","").ToUpperInvariant();
    static Process Launch(string args){
        if(!File.Exists(Tool)||Hash(Tool)!="E555C8A8D9DD1D6A26BCE1E3B0C2FCC3BEBE61930C474C6DB706FB24D282277B")
            throw new IOException("请补齐已核验的 iPhoneMirror 1.8.5 控制组件");
        var dir=Path.GetDirectoryName(Tool);
        var psi=new ProcessStartInfo(Tool,args){
            WorkingDirectory=dir,UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
            RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        psi.EnvironmentVariables["PATH"]=AppleCore.Folder+";"+dir+";"+Path.Combine(dir,"_internal")+";"+Environment.GetEnvironmentVariable("PATH");
        psi.EnvironmentVariables.Remove("IPHONE_MIRROR_USB_MUX_RESUME");
        var p=Process.Start(psi);p.BeginErrorReadLine();return p;
    }
    internal static string Query(string args,object request,int timeout=25000){
        using(var p=Launch(args)){
            var read=p.StandardOutput.ReadToEndAsync();
            try{
                var json=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(request)+"\n");
                p.StandardInput.BaseStream.Write(json,0,json.Length);p.StandardInput.Close();
                if(!p.WaitForExit(timeout))throw new TimeoutException();
                if(p.ExitCode!=0)throw new IOException("苹果设备未响应，请检查配对和网络。");
                return read.GetAwaiter().GetResult();
            }finally{if(!p.HasExited)try{p.Kill();}catch{}}
        }
    }
    sealed class SearchResult {public string @event{get;set;} public ApplePeer[] devices{get;set;}}
    internal static string SetupStatus(string id,bool wifi=false){
        if(!Valid(id))throw new IOException("设备标识无效");
        using(var p=Launch((wifi?"--enable-wifi-sync":"--check-setup")+" --usb --udid "+id)){
            p.StandardInput.Close();
            var read=p.StandardOutput.ReadToEndAsync();
            if(!p.WaitForExit(30000)){try{p.Kill();}catch{}throw new TimeoutException();}
            var data=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(read.GetAwaiter().GetResult());
            if(data!=null&&Value(data,"state")=="Completed"&&p.ExitCode==0)
                return wifi?"已开启 Wi-Fi 同步。请在同一局域网内查找已配对设备。":"信任及开发者模式检查通过。键鼠通道需单独验证。";
            string code=data==null?"":Value(data,"code");
            if(code.Contains("developer_mode"))return "该设备尚未开启开发者模式。请按上方路径开启后重启并确认。";
            if(code.Contains("wifi"))return "请检查设备的无线同步设置，或使用 USB 控制。";
            return "请保持 USB 连接，解锁并点「信任」，再检查授权。";
        }
    }
    public static ApplePeer[] Find(){
        var r=new JavaScriptSerializer().Deserialize<SearchResult>(Query("--discover-paired-devices",new{excludeUdids=new string[0]}));
        if(r?.@event!="paired_devices"||r.devices==null)throw new IOException("没有取得配对设备清单");
        return r.devices.Where(x=>Valid(x.udid)).ToArray();
    }
    public bool Ready{get;private set;}
    public bool IsClosed{get;private set;}
    internal bool KeyboardReady=>Ready&&canKey;
    public string State{get;private set;}="正在验证键鼠通道…";
    public readonly ApplePeer Target;
    readonly Dispatcher ui;
    readonly Action changed;
    readonly JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=4194304};
    Process worker;
    long generation,seq;
    bool canClip,canImages,canKey;
    readonly HashSet<int> held=new HashSet<int>();
    double lastX,lastY;
    bool touched;
    string request;
    TaskCompletionSource<string> pending;
    public bool CanHub{get;private set;}
    string hubId;
    TaskCompletionSource<Dictionary<string,object>> hub;
    public async Task<Dictionary<string,object>> Hub(string action,object args){
        if(!Ready||!CanHub)throw new IOException("请先开启该设备的控制通道");
        if(hub!=null)throw new IOException("设备正在处理上一项操作");
        if(action!="device_info"&&action!="shared_document_apps"&&action!="upload_file"&&action!="list_dir"&&action!="read_file")throw new IOException();
        var wait=hub=new TaskCompletionSource<Dictionary<string,object>>(TaskCreationOptions.RunContinuationsAsynchronously);
        hubId=Guid.NewGuid().ToString("N");
        try{
            Write(new{schema=Schema,kind="hub_request",requestId=hubId,generation,seq=++seq,action,arguments=args});
            if(await Task.WhenAny(wait.Task,Task.Delay(action=="upload_file"?605000:40000))!=wait.Task){
                Fail("设备响应超时，请检查操作结果后重新连接。");throw new IOException(State);
            }
            return await wait.Task;
        }finally{if(hub==wait)hub=null;}
    }
    public AppleInput(ApplePeer peer,Dispatcher dispatcher,Action update){
        if(!Valid(peer.udid))throw new IOException("请先选择已配对的苹果设备");
        Target=peer;ui=dispatcher;changed=update;
    }
    public void Start(){
        string ddi=ComponentInstall.HasDisk?Path.Combine(ComponentInstall.DdiRoot,"Xcode_iOS_DDI_Personalized"):
            Path.Combine(Path.GetDirectoryName(Tool),@"ddi\Xcode_iOS_DDI_Personalized");
        worker=Launch((Target.wired?"--usb":"--wireless")+" --rate-hz 120 --udid "+Target.udid+
            (Directory.Exists(ddi)?" --ddi-dir \""+ddi+"\"":""));
        var local=worker;
        Task.Run(async()=>{
            try{
                string line;
                while((line=await local.StandardOutput.ReadLineAsync().ConfigureAwait(false))!=null){
                    var data=line;
                    if(IsClosed||ui.HasShutdownStarted)break;
                    _=ui.BeginInvoke(new Action(()=>Handle(data)));
                }
            }catch(Exception){}
            finally{if(!ui.HasShutdownStarted)_=ui.BeginInvoke(new Action(()=>{if(!IsClosed)Fail("控制已断开，请重新连接");}));}
        });
    }
    static string Value(Dictionary<string,object> d,string name)=>d.TryGetValue(name,out var x)?Convert.ToString(x):"";
    internal static bool Match(Dictionary<string,object> d,ApplePeer peer){
        var id=Value(d,"udid");
        return Valid(id)&&Identity(id)==Identity(peer.udid)&&Value(d,"protocol")=="2"&&
            Value(d,"transport")== (peer.wired?"usb":"wireless") && d.TryGetValue("gateOpen",out var gate)&&gate is bool && (bool)gate &&
            Value(d,"authMode")!="mediastream";
    }
    void Handle(string line){
        if(IsClosed)return;
        try{
            var d=json.Deserialize<Dictionary<string,object>>(line);
            var code=Value(d,"code");
            switch(Value(d,"event")){
                case "ready":{
                    if(!Match(d,Target)||!long.TryParse(Value(d,"generation"),out generation)||generation<1){
                        Fail("设备身份或授权验证失败，已停止控制");return;
                    }
                    var caps=(d["capabilities"] as IEnumerable)?.Cast<object>().Select(x=>x.ToString()).ToList()??new List<string>();
                    if(!caps.Contains("iphoneMirror.usb_touch.v2")){Fail("设备未提供触控服务");return;}
                    CanHub=caps.Contains("iphoneMirror.hub.rpc.v1");
                    canKey=caps.Contains("iphoneMirror.usb_keyboard.v1")||caps.Contains("iphoneMirror.native_keyboard.v1");
                    canClip=caps.Contains("iphoneMirror.clipboard.rpc.v1");
                    canImages=caps.Contains("iphoneMirror.clipboard.image.v1");
                    held.Clear();touched=false;Ready=true;State=canKey?"键鼠控制已开启":"仅触控，键盘不可用";changed();break;
                }
                case "hub_result":
                    if(hub!=null&&hubId==Value(d,"requestId")&&Value(d,"generation")==generation.ToString()){
                        if(Value(d,"success")=="True"&&d.TryGetValue("result",out var r)&&r is Dictionary<string,object> map)hub.TrySetResult(map);
                        else hub.TrySetException(new IOException("设备未完成操作，请核对访问权限或目标应用。"));
                    }
                    break;
                case "clipboard_result":
                    if(pending!=null&&request==Value(d,"requestId")&&Value(d,"generation")==generation.ToString()){
                        if(Value(d,"success")=="True")pending.TrySetResult(Value(d,"text"));else pending.TrySetException(new IOException("设备剪贴板不可用，请检查权限或重新连接。"));
                    }
                    break;
                case "status":
                    if(code=="recovery_triggered"||code=="terminated"){
                        Ready=false;held.Clear();touched=false;pending?.TrySetCanceled();hub?.TrySetCanceled();frames.Clear();
                        State=code=="recovery_triggered"?"正在恢复控制，已释放所有输入":"控制已停止";changed();
                    }
                    break;
                case "error":case "user_action_required":
                    Fail(code.Contains("developer_mode")?"请在 iPhone / iPad 的「设置 → 隐私与安全性 → 开发者模式」开启，重启并确认后重连":
                        code.Contains("pair")||code.Contains("trust")?"请先通过 USB 信任电脑并完成配对":
                        code.Contains("image")||code.Contains("ddi")?"缺少匹配的开发者映像，请用 USB 完成首次准备":
                        "无法控制，请检查设备已解锁、配对及开发者服务 ("+Regex.Replace(code,@"[^a-z0-9_]","")+")");
                    break;
            }
        }catch(Exception){Fail("控制组件返回了无法识别的状态");}
    }
    internal static byte[] Encode(object message){
        var raw=Encoding.UTF8.GetBytes(new JavaScriptSerializer{MaxJsonLength=4194304}.Serialize(message));
        if(raw.Length>4194304)throw new IOException("控制消息过大");
        var frame=new byte[4+raw.Length];Buffer.BlockCopy(BitConverter.GetBytes(raw.Length),0,frame,0,4);
        Buffer.BlockCopy(raw,0,frame,4,raw.Length);return frame;
    }
    // Only the UI dispatcher owns the queue. Incrementing the epoch invalidates
    // pending movement after deactivation or an Android/iOS route switch.
    readonly Queue<Tuple<long,byte[]>> frames=new Queue<Tuple<long,byte[]>>();
    bool sending;
    async void Write(object message){
        if(!Ready||IsClosed)return;
        if(sending&&frames.Count<128){try{frames.Enqueue(Tuple.Create(generation,Encode(message)));}catch{Fail("控制消息过大");}return;}
        if(frames.Count>=128){Fail("控制通道拥堵，已安全断开");return;}
        try{
            frames.Enqueue(Tuple.Create(generation,Encode(message)));
            sending=true;
            while(frames.Count!=0&&!IsClosed){
                var next=frames.Dequeue();
                if(!Ready||next.Item1!=generation)continue;
                var stream=worker.StandardInput.BaseStream;
                var write=stream.WriteAsync(next.Item2,0,next.Item2.Length);
                if(await Task.WhenAny(write,Task.Delay(5000))!=write)throw new IOException();
                await write;await stream.FlushAsync();
            }
        }catch{if(!IsClosed)Fail("键鼠发送中断，请重新连接");}
        finally{sending=false;}
    }
    static long Now()=>(DateTime.UtcNow.Ticks-621355968000000000L)*100;
    public void Touch(string action,double x,double y){
        if(!Ready||(!touched&&action!="down")||double.IsNaN(x)||double.IsNaN(y))return;
        lastX=Math.Max(0,Math.Min(1,x));lastY=Math.Max(0,Math.Min(1,y));touched=action!="up";
        Write(new{schema=Schema,generation,kind="touch_batch",seq=++seq,timestampNs=Now(),
             points=new[]{new{pointerId=0,action,normalizedX=lastX,normalizedY=lastY}}});
    }
    internal static int Usage(Key k){
        if(k>=Key.A&&k<=Key.Z)return (int)k-(int)Key.A+4;
        if(k>=Key.D1&&k<=Key.D9)return (int)k-(int)Key.D1+30;
        if(k>=Key.F1&&k<=Key.F12)return (int)k-(int)Key.F1+58;
        if(k>=Key.NumPad1&&k<=Key.NumPad9)return (int)k-(int)Key.NumPad1+89;
        switch(k){
            case Key.D0:return 39;case Key.Return:return 40;case Key.Escape:return 41;case Key.Back:return 42;case Key.Tab:return 43;case Key.Space:return 44;
            case Key.OemMinus:return 45;case Key.OemPlus:return 46;case Key.OemOpenBrackets:return 47;case Key.OemCloseBrackets:return 48;case Key.OemPipe:return 49;
            case Key.OemSemicolon:return 51;case Key.OemQuotes:return 52;case Key.OemTilde:return 53;case Key.OemComma:return 54;case Key.OemPeriod:return 55;case Key.OemQuestion:return 56;
            case Key.CapsLock:return 57;case Key.Insert:return 73;case Key.Home:return 74;case Key.PageUp:return 75;case Key.Delete:return 76;case Key.End:return 77;case Key.PageDown:return 78;
            case Key.Right:return 79;case Key.Left:return 80;case Key.Down:return 81;case Key.Up:return 82;case Key.NumPad0:return 98;
            case Key.LeftCtrl:return 227;case Key.RightCtrl:return 231;
            case Key.LeftShift:return 225;case Key.RightShift:return 229;case Key.LeftAlt:return 226;case Key.RightAlt:return 230;
        }
        return 0;
    }
    public void Home(bool press){
        Write(new{schema=Schema,generation,kind="button_event",seq=++seq,usagePage=12,usageCode=64,state=press?"down":"up"});
    }
    void Keyboard()=>Write(new{schema=Schema,generation,kind="keyboard_batch",releaseAll=held.Count==0,seq=++seq,timestampNs=Now(),usages=held.OrderBy(x=>x).ToArray()});
    public bool KeyState(Key key,bool down){
        int value=Usage(key);if(!Ready||!canKey||value==0)return false;
        if(down?held.Count<30&&held.Add(value):held.Remove(value))Keyboard();
        return true;
    }
    public void Release(){
        if(touched)Touch("up",lastX,lastY);
        if(held.Count>0){held.Clear();Keyboard();}
    }
    public async Task<string> Clip(string kind,string text=null){
        if(!Ready||!canClip||kind.EndsWith("image")&&!canImages)throw new IOException("需已授权的剪贴板控制通道");
        if(pending!=null)throw new IOException("上一个剪贴板动作尚未结束");
        if(text?.Length>3740000||text!=null&&!kind.EndsWith("image")&&Encoding.UTF8.GetByteCount(text)>65536)throw new IOException("剪贴板内容过大");
        var tcs=pending=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        request=Guid.NewGuid().ToString("N");
        try{
            Write(new{schema=Schema,kind,requestId=request,generation,seq=++seq,text});
            if(await Task.WhenAny(tcs.Task,Task.Delay(35000))!=tcs.Task){Fail("剪贴板请求超时，控制已暂停");throw new IOException(State);}
            return await tcs.Task;
        }finally{if(pending==tcs)pending=null;}
    }
    void Fail(string note){State=note;Dispose();changed();}
    public void Dispose(){
        if(IsClosed)return;
        IsClosed=true;Ready=false;pending?.TrySetCanceled();hub?.TrySetCanceled();frames.Clear();held.Clear();
        var p=worker;worker=null;
        if(p==null)return;
        Task.Run(()=>{
            try{try{p.StandardInput.Close();}catch{}if(!p.WaitForExit(12000))p.Kill();}
            catch{}finally{p.Dispose();}
        });
    }
}
}
