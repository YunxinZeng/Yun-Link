// Yun Link: a separate scrcpy display, never a mirror of display 0.
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace DroidDesk {
internal sealed class WirelessDesktop {
    readonly Port route;
    readonly string user,package;
    readonly Process player;
    readonly TaskCompletionSource<int> created=new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
    int display;
    int stopping;
    public Process Window=>player;
    public bool Running=>!player.HasExited;
    internal static int ParseDisplay(string line){
        var match=Regex.Match(line??"", @"(?:^|\s)New display: 1920x1080/160 \(id=([1-9][0-9]{0,8})\)\s*$");
        return match.Success?int.Parse(match.Groups[1].Value,CultureInfo.InvariantCulture):0;
    }
    internal static string Args(Port port,bool sound){
        if(port?.Ready!=true || !port.Wifi || port.Emulated || string.IsNullOrEmpty(port.Transport))
            throw new InvalidOperationException("请先配对并连接所选设备的无线调试。");
        return Bridge.Target(port.Address)+"--new-display=1920x1080/160 --no-vd-system-decorations "+
            "--max-fps=60 --video-bit-rate=16M --no-clipboard-autosync --keyboard=sdk --prefer-text "+
            (sound?"":"--no-audio ")+"--window-title=\"Yun Link · 无线桌面\"";
    }
    static string Query(Port p,string command,int timeout=6500){
        if(p?.Epoch?.Alive!=true)throw new Disconnected();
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
    public static WirelessDesktop Start(Port p,bool sound){
        var args=Args(p,sound);
        if(!File.Exists(Bridge.Scrcpy)||!File.Exists(ImeRelay.Server))throw new IOException("请补齐 Yun Link 的投屏与输入组件。");
        var user=Query(p,"am get-current-user").Trim();
        if(!Regex.IsMatch(user,@"\A(?:0|[1-9][0-9]{0,5})\z"))throw new IOException("无法确认 Android 用户。");
        var id=Bridge.DockClientAtLeast(Query(p,"pm list packages --user "+user+" --show-versioncode -e "+Bridge.ClientPackage),121531049);
        if(id==null)throw new InvalidOperationException("请先安装 Yun Link 底座 1.3.2-dock.3 或更新版。");
        CheckIdle(p,id,user);
        var connection=new WirelessDesktop(p,user,id,args);
        try{
            connection.Attach();
            return connection;
        }catch{
            connection.Close();
            throw;
        }
    }
    WirelessDesktop(Port p,string user,string id,string args){
        this.route=p;this.user=user;package=id;
        var psi=Bridge.Config(Bridge.Scrcpy,args);
        ImeRelay.Configure(psi,true,false);
        psi.RedirectStandardOutput=psi.RedirectStandardError=true;
        psi.StandardOutputEncoding=psi.StandardErrorEncoding=Encoding.UTF8;
        player=new Process{StartInfo=psi};
        DataReceivedEventHandler line=(s,e)=>{
            int createdId=ParseDisplay(e.Data);
            if(createdId>0)created.TrySetResult(createdId);
        };
        player.OutputDataReceived+=line;
        player.ErrorDataReceived+=line;
        player.Exited+=(s,e)=>created.TrySetResult(0);
        player.EnableRaisingEvents=true;
        player.Start();
        player.BeginOutputReadLine();
        player.BeginErrorReadLine();
    }
    void Attach(){
        if(!created.Task.Wait(14000)||(display=created.Task.Result)==0||!Running)
            throw new IOException("无线虚拟屏未创建。请检查设备连接、解锁状态和系统多屏支持。");
        if(Query(route,"am get-current-user").Trim()!=user)throw new Disconnected();
        CheckIdle(route,package,user);
        if(!Running)throw new Disconnected();
        string result=Query(route,"am start -W --user "+user+" --display 0 -n "+package+
            "/com.limelight.DockPcEntry --ei monitor "+display,15000);
        if(!Regex.IsMatch(result,@"(?m)^Status: ok\s*$"))throw new IOException("无法打开无线桌面。请在设备上确认启动提示。");
        for(int n=0;n<18&&Running;n++){
            Thread.Sleep(230);
            if(Attached())return;
        }
        throw new IOException("设备未确认本次无线桌面，请解锁后重试。已保留其他屏幕。");
    }
    bool Attached(){
        var reply=Query(route,"content query --user "+user+" --uri content://"+package+".window/pc");
        return Regex.IsMatch(reply,@"(?m)^Row: 0 display="+display+@"\s*$");
    }
    public void Watch(Action ended){
        Task.Run(()=>{
            try{
                int lost=0;
                while(!player.WaitForExit(3000)){
                    // Only read the session's display number. No app list or screen capture fallback.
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
