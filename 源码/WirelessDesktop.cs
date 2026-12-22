// Yun Link • independent virtual displays via the bundled scrcpy 5.0.1.
// Native flexible resizing uses scrcpy's resizeDisplay control message. No wm
// override, no default display ID, no enumeration of unrelated projection windows.
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;

namespace DroidDesk {
internal sealed class DesktopSize {
    internal readonly int Width, Height, Dpi;
    internal readonly bool Flex;
    internal static readonly DesktopSize Default=new DesktopSize(1920,1080,160,true);
    internal string Size=>Width.ToString(CultureInfo.InvariantCulture)+"x"+Height.ToString(CultureInfo.InvariantCulture);
    internal string Spec=>Size+"/"+Dpi.ToString(CultureInfo.InvariantCulture);
    internal string Label=>Width+" × "+Height+"  ·  "+Dpi+" dpi";
    public override string ToString()=>Spec+(Flex?"":"/fixed");
    DesktopSize(int width,int height,int dpi,bool flex){Width=width;Height=height;Dpi=dpi;Flex=flex;}
    internal static DesktopSize Parse(string value){
        var m=Regex.Match(value??"", @"\A([1-9][0-9]{0,4})x([1-9][0-9]{0,4})/([1-9][0-9]{0,4})(/fixed)?\z");
        // scrcpy transmits sizes as unsigned 16-bit integers; Android sizes and
        // the frame's pixel count must also fit the encoder's integer arithmetic.
        if(!m.Success || !ushort.TryParse(m.Groups[1].Value,out var w) ||
           !ushort.TryParse(m.Groups[2].Value,out var h) || !ushort.TryParse(m.Groups[3].Value,out var dpi) ||
           (long)w*h>int.MaxValue)return null;
        return new DesktopSize(w,h,dpi,!m.Groups[4].Success);
    }
    internal string Aspect {
        get{
            int a=Width,b=Height;
            while(b!=0){int remainder=a%b;a=b;b=remainder;}
            int x=Width/a, y=Height/a;
            if((x==8&&y==5)||(x==5&&y==8)){x*=2;y*=2;}
            if((x==7&&y==3)||(x==3&&y==7)){x*=3;y*=3;}
            return x+" : "+y;
        }
    }
}
internal sealed class WirelessDesktop {
    readonly Port route;
    readonly string user,package;
    readonly Process player;
    readonly TaskCompletionSource<int> created=new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
    int display;
    int stopping;
    public Process Window=>player;
    public bool Running=>!player.HasExited;
    public int DisplayId=>display;
    public DesktopSize Initial {get;private set;}
    public string ControlNotice {get;private set;}="";
    public bool ControlReady {get;private set;}
    internal static int ParseDisplay(string line,DesktopSize profile,out DesktopSize actual){
        actual=null;
        var match=Regex.Match(line??"", @"\A(?:\[server\]\s+)?(?:INFO:\s+)?New display: ([1-9][0-9]{0,4}x[1-9][0-9]{0,4}/[1-9][0-9]{0,4}) \(id=([1-9][0-9]{0,8})\)\s*\z");
        if(!match.Success)return 0;
        var parsed=DesktopSize.Parse(match.Groups[1].Value+(profile.Flex?"":"/fixed"));
        // NewDisplayCapture may align or downsize a requested resolution.
        // Only the newly created ID from this process's own output is eligible.
        if(parsed==null || parsed.Dpi!=profile.Dpi)return 0;
        actual=parsed;
        return int.Parse(match.Groups[2].Value,CultureInfo.InvariantCulture);
    }
    internal static int ParseDisplay(string line)=>ParseDisplay(line,DesktopSize.Default,out _);
    internal static string Args(Port port,bool sound,DesktopSize profile=null){
        if(port?.Ready!=true||string.IsNullOrEmpty(port.Transport))
            throw new InvalidOperationException("请通过 USB 或无线调试连接并授权设备。");
        var size=profile??DesktopSize.Default;
        return Bridge.Target(port.Address)+"--new-display="+size.Spec+" --no-vd-system-decorations "+
            (size.Flex?"--flex-display ":"--no-window-aspect-ratio-lock ")+
            "--render-fit=letterbox --max-fps=60 --video-bit-rate=16M --no-clipboard-autosync "+
            "--keyboard=sdk --mouse=sdk --prefer-text "+(sound?"":"--no-audio ")+
            "--window-title=\"Yun Link · 安卓虚拟桌面\"";
    }
    static string Query(Port p,string command,int timeout=6500){
        if(p?.Epoch?.Alive!=true || string.IsNullOrEmpty(p.Transport))throw new Disconnected();
        var reply=Bridge.Run(p.Pinned+"shell "+command,timeout);
        if(!p.Epoch.Alive)throw new Disconnected();
        return reply;
    }
    static void CheckIdle(Port p,string id,string user){
        using(var wire=new AdbWire(p,CancellationToken.None,3500)){
            var state=Bridge.InspectDock(wire.Shell(Bridge.DockSnapshot),id,user);
            if(state==Bridge.DockState.Guest)throw new InvalidOperationException("请先在设备保存并退出 Linux 或虚拟机，再切换到电脑。");
            if(state==Bridge.DockState.Unknown)throw new InvalidOperationException("无法核对底座会话，请刷新设备后重试。");
        }
    }
    public static WirelessDesktop Start(Port p,bool sound,DesktopSize size=null,Func<bool> selected=null){
        size=size??DesktopSize.Default;
        var args=Args(p,sound,size);
        if(!File.Exists(Bridge.Scrcpy)||!File.Exists(ImeRelay.Server))throw new IOException("缺少投屏或键盘输入组件，请使用完整的 Yun Link 桌面端目录。");
        bool Same()=>p.Epoch?.Alive==true&&(selected==null||selected());
        if(!Same())throw new Disconnected();
        var user=Query(p,"am get-current-user").Trim();
        if(!Regex.IsMatch(user,@"\A(?:0|[1-9][0-9]{0,5})\z"))throw new IOException("无法确认 Android 用户。");
        var packages=Query(p,"pm list packages --user "+user+" --show-versioncode -e "+Bridge.ClientPackage);
        var id=Bridge.DockClientAtLeast(packages,121531049);
        if(id==null)throw new InvalidOperationException("请在所选设备安装 Yun Link 1.4.0。");
        bool current=user=="0"&&id==DockControl.Package&&Bridge.DockClientAtLeast(packages,121531057)==id;
        CheckIdle(p,id,user);
        if(!Same())throw new Disconnected();
        var connection=new WirelessDesktop(p,user,id,args,size);
        try{
            connection.Attach(current,Same);
            if(!Same())throw new Disconnected();
            if(current){
                try{
                    DockControl.Request(p,DockControl.Action.Start,()=>connection.Running&&Same());
                    connection.ControlReady=true;
                }catch(Disconnected){throw;}
                catch(Exception ex)when(ex is IOException||ex is InvalidOperationException||ex is System.Net.Sockets.SocketException){
                    connection.ControlNotice="平板外屏控制未就绪。"+ex.Message;
                }
            }else connection.ControlNotice="如需平板外屏控制，请在主用户安装与电脑配套的 Yun Link 1.4.0。";
            if(!Same()||!connection.Running)throw new Disconnected();
            return connection;
        }catch{
            connection.Close();
            connection.Window.Dispose();
            throw;
        }
    }
    WirelessDesktop(Port p,string user,string id,string args,DesktopSize profile){
        route=p;this.user=user;package=id;
        var psi=Bridge.Config(Bridge.Scrcpy,args);
        ImeRelay.Configure(psi,true,false);
        psi.RedirectStandardOutput=psi.RedirectStandardError=true;
        psi.StandardOutputEncoding=psi.StandardErrorEncoding=Encoding.UTF8;
        player=new Process{StartInfo=psi};
        DataReceivedEventHandler line=(s,e)=>{
            int createdId=ParseDisplay(e.Data,profile,out var actual);
            if(createdId>0){
                Initial=actual;
                created.TrySetResult(createdId);
            }
        };
        player.OutputDataReceived+=line;
        player.ErrorDataReceived+=line;
        player.Exited+=(s,e)=>created.TrySetResult(0);
        player.EnableRaisingEvents=true;
        player.Start();
        player.BeginOutputReadLine();
        player.BeginErrorReadLine();
    }
    void Attach(bool current,Func<bool> selected){
        if(!created.Task.Wait(16000)||(display=created.Task.Result)==0||!Running)
            throw new IOException("虚拟屏未创建。请检查调试连接、系统多屏支持，或尝试较小的分辨率。");
        if(!selected()||Query(route,"am get-current-user").Trim()!=user)throw new Disconnected();
        CheckIdle(route,package,user);
        bool Ready(){
            try{return Attached();}
            catch(Disconnected){throw;}
            catch(Exception){if(!selected())throw new Disconnected();return false;}
        }
        bool WaitForDesktop(int count){
            for(int n=0;n<count&&Running;n++){
                if(!selected())throw new Disconnected();
                Thread.Sleep(250);
                if(Ready())return true;
            }
            return false;
        }
        // The signed Android client checks shell UID, scrcpy origin and display flags.
        // This avoids the launcher chooser on systems with multiple application clones.
        if(current&&Running&&selected()){
            bool accepted=false;
            try{
                var result=Query(route,"content call --user 0 --uri content://"+package+
                    ".window --method dock.pc --arg "+display);
                accepted=Regex.IsMatch(result,@"\baccepted=true\b");
            }catch(Exception){if(!selected())throw new Disconnected();}
            if(WaitForDesktop(accepted?10:2))return;
        }
        if(!Running||!selected()||Query(route,"am get-current-user").Trim()!=user)throw new Disconnected();
        CheckIdle(route,package,user);
        if(Ready())return;
        string reply=Query(route,"am start -W --user "+user+" --display 0 -n "+package+
            "/com.limelight.DockPcEntry --ei monitor "+display,15000);
        if(!Regex.IsMatch(reply,@"(?m)^Status: ok\s*$"))throw new IOException("无法打开虚拟桌面，请先在安卓主用户启动底座。");
        if(WaitForDesktop(60))return;
        throw new IOException("安卓未确认新桌面。请在设备上解锁并选择底座主用户，然后重试。");
    }
    bool Attached(){
        var reply=Query(route,"content query --user "+user+" --uri content://"+package+".window/pc");
        return Regex.IsMatch(reply,@"\ARow: 0 display="+display+@"\s*\z");
    }
    public string ReadSize(){
        if(!Running||display<=0||!Attached())throw new Disconnected();
        var value=Query(route,"wm size -d "+display);
        var match=Regex.Match(value,@"\A(?:Physical size: )([0-9]{1,5}x[0-9]{1,5})(?:\s+Override size: ([0-9]{1,5}x[0-9]{1,5}))?\s*\z");
        if(!match.Success)return "";
        return match.Groups[2].Success?match.Groups[2].Value:match.Groups[1].Value;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Bounds {internal int X,Y,Right,Bottom;}
    [DllImport("user32.dll")]static extern bool GetClientRect(IntPtr h,out Bounds b);
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr h,out Bounds b);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
    [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr h,IntPtr next,int left,int top,int width,int height,uint flags);
    [DllImport("user32.dll")]static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")]static extern bool IsIconic(IntPtr h);
    internal string ClientSize(){
        if(!Running)return "";
        player.Refresh();
        var h=player.MainWindowHandle;
        if(h==IntPtr.Zero||GetWindowThreadProcessId(h,out int pid)==0||pid!=player.Id||!GetClientRect(h,out var client))return "";
        return client.Right+"x"+client.Bottom;
    }
    // Change only the owned SDL window. In flex mode scrcpy tells this session's
    // VirtualDisplay to resize; in fixed mode only the viewport changes.
    public void ResizeWindow(int width,int height){
        if(!Running||display<=0)throw new Disconnected();
        player.Refresh();
        var h=player.MainWindowHandle;
        if(h==IntPtr.Zero || GetWindowThreadProcessId(h,out int pid)==0 || pid!=player.Id ||
            !GetWindowRect(h,out var box)||!GetClientRect(h,out var client))
            throw new IOException("投屏窗口尚未就绪，请稍后重试。");
        if(IsZoomed(h)||IsIconic(h))throw new IOException("请先还原投屏窗口。");
        int extraW=box.Right-box.X-client.Right,extraH=box.Bottom-box.Y-client.Bottom;
        if(width<=0||height<=0||width>65535||height>65535||
           !SetWindowPos(h,IntPtr.Zero,0,0,width+extraW,height+extraH,0x0016))
            throw new IOException("无法调整当前窗口，请退出全屏后重试。");
    }
    public void Watch(Action ended){
        Task.Run(()=>{
            try{
                int lost=0;
                while(!player.WaitForExit(3000)){
                    try{lost=Attached()?0:lost+1;}catch{lost++;}
                    if(lost>=2){Close();break;}
                }
            }finally{ended();}
        });
    }
    public void Close(){
        if(Interlocked.Exchange(ref stopping,1)!=0)return;
        try{
            if(Running){
                player.Refresh();
                if(!player.CloseMainWindow()||!player.WaitForExit(2400)){
                    if(Running)player.Kill();
                }
            }
        }catch(InvalidOperationException){}
    }
}
}
