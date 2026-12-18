// LinkDesk adapter for Mirract 1.8.5 FirstRunDriverHost. The driver helper
// performs vendor verification, elevation, installation and rollback.
using System;
using System.IO;
using System.IO.Pipes;
using System.Diagnostics;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Web.Script.Serialization;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DroidDesk {
internal sealed class CableDevice {
    public string Serial{get;set;}
    public string Name{get;set;}
    public bool Healthy{get;set;}
    public bool FilterInstalled{get;set;}
    internal string Key=>UsbSetup.Key(Serial);
    internal string Udid=>Key.Length==24?Key.Insert(8,"-"):Key;
    public override string ToString()=>(string.IsNullOrWhiteSpace(Name)?"Apple USB":Name)+" · "+FileNames.Badge(Key);
}
internal sealed class UsbEnvironment {
    public bool AppleReady{get;set;}
    public bool UsbInstalled{get;set;}
    public bool UsbFilesMatch{get;set;}
    public bool UsbRunning{get;set;}
}
internal sealed class UsbReport {
    public string Stage{get;set;}
    public bool Success{get;set;}
    public CableDevice[] Devices{get;set;}
    public UsbEnvironment Environment{get;set;}
    public string Detail{get;set;}
}
internal static class UsbSetup {
    internal static string Key(string serial)=>(serial??"").Replace("-","").ToUpperInvariant();
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe,out uint client);
    static async Task<T> Limit<T>(Task<T> work,DateTime until){
        var left=until-DateTime.UtcNow;
        if(left<=TimeSpan.Zero||await Task.WhenAny(work,Task.Delay(left))!=work)throw new TimeoutException("驱动程序响应超时，请重新检测。");
        return await work;
    }
    internal static async Task<UsbReport> Run(string mode,string serial="",Action<string> report=null){
        if(mode!="diagnose"&&mode!="inspect"&&mode!="prepare")throw new ArgumentException();
        if(mode!="diagnose"&&!AppleInput.Valid(serial))throw new IOException("请选择一个 USB 设备。");
        var file=Path.Combine(AppleCore.Folder,"iPhoneMirror.Driver.exe");
        using(var exe=File.OpenRead(file))
        using(var sha=SHA256.Create()){
            if(BitConverter.ToString(sha.ComputeHash(exe)).Replace("-","")!="765BA07A3FB217C59DEC05992EDBABA2AE99D3860B03D103C8DED929427AC2B3")
                throw new IOException("驱动工具校验失败，请重新解压完整包。");
            var id=Guid.NewGuid().ToString("N");
            var security=new PipeSecurity();
            security.SetAccessRuleProtection(true,false);
            security.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User,PipeAccessRights.FullControl,AccessControlType.Allow));
            var info=new ProcessStartInfo(file,"--first-run-pipe "+id+" "+mode+" \""+serial+"\" --language zh-CN"){
                WorkingDirectory=AppleCore.Folder,UseShellExecute=false,CreateNoWindow=true};
            using(var pipe=new NamedPipeServerStream("iPhoneMirror.setup."+id,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous,4096,4096,security))
            using(var p=Process.Start(info)){
                var connect=pipe.WaitForConnectionAsync();
                if(await Task.WhenAny(connect,Task.Delay(20000))!=connect)throw new IOException("驱动工具未就绪，请重试。");
                await connect;
                if(!GetNamedPipeClientProcessId(pipe.SafePipeHandle,out uint pid)||pid!=p.Id)throw new IOException("驱动通道身份不匹配。");
                using(var reader=new StreamReader(pipe,Encoding.UTF8,true,4096,true)){
                    var until=DateTime.UtcNow.AddSeconds(mode=="prepare"?720:45);
                    var parser=new JavaScriptSerializer{MaxJsonLength=65536};
                    UsbReport last=null;
                    while(true){
                        var line=await Limit(reader.ReadLineAsync(),until);
                        if(line==null)break;
                        last=parser.Deserialize<UsbReport>(line);
                        if(last==null)throw new InvalidDataException();
                        report?.Invoke(last.Stage);
                    }
                    if(last==null||!await Limit(Task.Run(()=>p.WaitForExit(6000)),until))throw new IOException("驱动工具未返回结果。");
                    if(p.ExitCode!=0)last.Success=false;
                    return last;
                }
            }
        }
    }
    internal static string State(UsbReport r){
        switch(r.Stage){
            case "Restart":return "请重启 Windows 后重新检测。";
            case "Replug":return "驱动已处理。请拔插这台设备，解锁并点「信任」后重新检测。";
            case "Busy":return "另一个驱动任务正在运行，请稍后检测。";
            case "Disconnected":return "设备已断开，请重新插线并选择。";
            case "Cancelled":return "已取消安装。";
            case "AppleFailed":return "Apple USB 支持安装失败，请检查网络和 Windows 安装权限。";
            default:return r.Success?"USB 投屏驱动已就绪。":"驱动未就绪。"+(r.Detail??"请重新接入并检测。");
        }
    }
}
internal partial class Desk {
    bool checkingCable,installingCable;
    string keyboardVerified;
    async Task VerifyCableKeyboard(CableDevice target,System.Threading.CancellationToken token){
        token.ThrowIfCancellationRequested();
        if(target==null||target!=Cable)throw new IOException("请选择已连接的 USB 设备。");
        var current=await UsbSetup.Run("diagnose");
        token.ThrowIfCancellationRequested();
        if(!current.Success||current.Devices?.Count(x=>x.Key==target.Key)!=1||target!=Cable)
            throw new IOException("所选设备已断开，请重新检测。");
        var existing=iosList.Values.Select(d=>d.Input).FirstOrDefault(x=>x!=null&&!x.IsClosed&&UsbSetup.Key(x.Target.udid)==target.Key);
        if(existing!=null){
            if(existing.KeyboardReady&&existing.Target.wired)return;
            throw new IOException("请先结束这台设备已有的键鼠会话后再验证。");
        }
        var peer=new ApplePeer{udid=target.Udid,name=target.Name,wired=true};
        var result=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        AppleInput probe=null;
        probe=new AppleInput(peer,Window.Dispatcher,()=>{
            if(probe.Ready||probe.IsClosed)result.TrySetResult(probe.KeyboardReady);
        });
        using(probe){
            probe.Start();
            var timeout=Task.Delay(180000,token);
            var first=await Task.WhenAny(result.Task,timeout);
            token.ThrowIfCancellationRequested();
            if(first!=result.Task)throw new IOException("设备验证超时，请解锁、信任并检查开发者模式。");
            if(!await result.Task||!probe.KeyboardReady)throw new IOException(probe.State);
            if(Cable!=target)throw new IOException("设备已切换，请重新验证。");
        }
    }
    ComboBox CableBox=>Get<ComboBox>("CableDevices");
    CableDevice Cable=>CableBox.SelectedItem as CableDevice;
    void SetupCable(){
        On("OpenDrivers",()=>Pane(7));On("IosDrivers",()=>Pane(7));On("SettingsDrivers",()=>Pane(7));
        On("RefreshCable",RefreshCable);On("InstallCable",InstallCable);
        On("CheckKeyboard",CheckKeyboard);
        On("EnableAppleWifi",async()=>{
            var selectedDevice=Cable;
            if(selectedDevice==null||checkingCable||installingCable)return;
            checkingCable=true;LockCable();
            Set("KeyboardStatus","正在为所选 USB 设备启用 Wi-Fi 同步…");
            try{
                var result=await Task.Run(()=>AppleInput.SetupStatus(selectedDevice.Udid,true));
                Set("KeyboardStatus",result);FindApplePeers();
            }catch(Exception){Set("KeyboardStatus","请保持 USB 连接并信任电脑，再尝试开启 Wi-Fi 同步。");}
            finally{checkingCable=false;LockCable();}
        });
        CableBox.SelectionChanged+=(s,e)=>{if(!checkingCable&&!installingCable)PaintCable();};
        Window.Closing+=(s,e)=>{if(installingCable){e.Cancel=true;Tell("请等待 USB 驱动安装结束。");}};
    }
    void LockCable(){
        CableBox.IsEnabled=Btn("RefreshCable").IsEnabled=!checkingCable&&!installingCable&&keyboardJob==null;
        Btn("GetAppleExtras").IsEnabled=keyboardJob!=null||(Cable!=null&&!checkingCable&&!installingCable);
        Btn("InstallCable").IsEnabled=Btn("CheckKeyboard").IsEnabled=Btn("EnableAppleWifi").IsEnabled=Cable!=null&&!checkingCable&&!installingCable&&keyboardJob==null;
    }
    UsbEnvironment cableStack;
    void PaintCable(){
        var d=Cable;
        if(d==null||d.Key!=keyboardVerified)keyboardVerified=null;
        RenderComponent(true,null);LockCable();
        Set("CableStatus",d==null?(CableBox.Items.Count==0?"未发现 USB 设备。请用数据线连接并解锁。":"请选择本次要安装驱动的设备。"):
            cableStack?.AppleReady!=true?"缺少 Apple USB 支持，点击安装可自动准备。":
            d.FilterInstalled&&d.Healthy&&cableStack.UsbFilesMatch&&cableStack.UsbRunning?"该设备的 USB 投屏驱动已就绪。":
            "已识别 USB，当前设备尚需安装或修复采集驱动。");
        Set("KeyboardStatus",keyboardVerified!=null?"此设备已通过触控和键盘验证。":"仅键鼠控制需要信任、开发者模式和开发者映像。");
    }
    async void RefreshCable(){
        if(checkingCable||installingCable||keyboardJob!=null)return;
        string preferred=SelectedApple?.Wireless==false?UsbSetup.Key(SelectedApple.Id):Cable?.Key;
        checkingCable=true;LockCable();Set("CableStatus","正在检查 USB 和当前设备的采集驱动…");
        try{
            var r=await UsbSetup.Run("diagnose");
            if(!r.Success||r.Devices==null)throw new IOException("无法读取 USB 状态。");
            cableStack=r.Environment;
            var rows=r.Devices.Where(x=>AppleInput.Valid(x.Serial)).GroupBy(x=>x.Key).Select(g=>g.First()).ToArray();
            foreach(var row in rows){
                var known=iosList.Values.FirstOrDefault(x=>!x.Wireless&&UsbSetup.Key(x.Id)==row.Key);
                if(known!=null)row.Name=known.Label;
            }
            CableBox.ItemsSource=rows;
            CableBox.SelectedItem=rows.FirstOrDefault(x=>x.Key==preferred)??(rows.Length==1&&preferred==null?rows[0]:null);
            PaintCable();
        }catch(Exception ex){CableBox.ItemsSource=null;Set("CableStatus","检测失败。"+ex.GetBaseException().Message);}
        finally{checkingCable=false;LockCable();}
    }
    async void InstallCable(){
        var d=Cable;if(d==null||checkingCable||installingCable)return;
        if(iosList.Values.Any(x=>!x.Wireless&&UsbSetup.Key(x.Id)==d.Key&&(x.Video!=null||x.Transferring||x.Input?.Ready==true))){
            Set("CableStatus","请先停止这台设备的 USB 投屏、传输和控制。");return;
        }
        installingCable=true;LockCable();
        try{
            Set("CableStatus","正在复核所选 USB 设备…");
            var inventory=await UsbSetup.Run("diagnose");
            if(Cable!=d||inventory.Devices?.Count(x=>x.Key==d.Key)!=1||!inventory.Success)throw new IOException("设备已变更，请重新检测。");
            var result=await UsbSetup.Run("prepare",d.Serial,stage=>{
                Set("CableStatus",stage=="Apple"?"正在安装 Apple USB 支持，请确认 Windows 提示。":stage=="Usb"?"正在为所选设备安装采集驱动，请确认 Windows 提示。":"正在检查所选设备…");
            });
            if(result.Success&&result.Stage=="Result")result=await UsbSetup.Run("inspect",d.Serial);
            Set("CableStatus",UsbSetup.State(result));
            RefreshApple(true);
        }catch(Exception ex){Set("CableStatus","安装未完成。"+ex.GetBaseException().Message);}
        finally{installingCable=false;LockCable();}
    }
    async void CheckKeyboard(){
        var d=Cable;if(d==null||checkingCable||installingCable)return;
        checkingCable=true;LockCable();Set("KeyboardStatus","正在检查信任与开发者模式…");
        try{
            string message=await Task.Run(()=>AppleInput.SetupStatus(d.Udid));
            if(Cable==d){Set("KeyboardStatus",message);if(!message.StartsWith("信任及开发者模式检查通过"))keyboardVerified=null;RenderComponent(true,null);}
        }catch(Exception){Set("KeyboardStatus","请解锁 iPhone 或 iPad，在设备上点「信任」再重试。");}
        finally{checkingCable=false;LockCable();}
    }
}
}
