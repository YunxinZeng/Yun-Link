using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;

namespace DroidDesk {
// Explicit, one-shot ADB actions. Only the installed, verified Yun Link APK may
// supply code to app_process. Never select by title, package prefix or certificate hashCode.
internal static class DockControl {
    internal enum Action { Start, Stop, Status }
    internal const string Package=Bridge.ClientPackage;
    internal const string Inspect="am get-current-user && pm list packages --user 0 --show-versioncode -e "+Package+
        " | grep -F 'package:"+Package+" versionCode:' && pm path --user 0 "+Package;
    internal const string Ready="YUN_DOCK_READY",Off="YUN_DOCK_OFF";
    const string ApkResource="YunLink.Dock.SHA256";
    static readonly Regex PathPattern=new Regex(@"\A/data/app/(?:~~[a-zA-Z0-9_=-]+/)?"+
        Regex.Escape(Package)+@"-[a-zA-Z0-9_=-]+/base\.apk\z");
    internal static string VerifiedBuild(){
        using(var stream=typeof(DockControl).Assembly.GetManifestResourceStream(ApkResource)){
            if(stream==null)return "";
            using(var reader=new StreamReader(stream))return reader.ReadToEnd().Trim();
        }
    }
    internal static string ParseApk(string snapshot){
        var rows=snapshot.Replace("\r\n","\n").TrimEnd('\n').Split('\n');
        if(rows[0]!="0")throw new InvalidOperationException("请切换到平板主用户，外屏控制只支持用户 0。");
        if(rows.Length!=3||rows[1]!="package:"+Package+" versionCode:121531057"||
           !rows[2].StartsWith("package:",StringComparison.Ordinal)||!PathPattern.IsMatch(rows[2].Substring(8)))
            throw new InvalidOperationException("请在平板主用户安装与本机配套的 Yun Link 1.4.0。");
        return rows[2].Substring(8);
    }
    internal static string Execute(Action action,string trustedHash,Func<string,string> shell,Func<bool> selected){
        if(!Regex.IsMatch(trustedHash??"",@"\A[0-9a-fA-F]{64}\z"))
            throw new InvalidOperationException("此版本未绑定安卓安装包，请使用配套的 Windows 版。");
        string Query(string stage,string command,bool readOnly=true){
            for(int attempt=0;;attempt++){
                if(!selected())throw new Disconnected();
                try{
                    var reply=shell(command);
                    if(!selected())throw new Disconnected();
                    return reply;
                }catch(Disconnected){throw;}
                catch(UnauthorizedAccessException){throw new InvalidOperationException(stage+"未获系统授权，请确认 ADB 权限。");}
                catch(Exception ex)when(ex is IOException||ex is System.Net.Sockets.SocketException){
                    // The provider may still be cold immediately after installing the
                    // APK. Never replay a start/stop, switch transports or assume OFF.
                    if(readOnly&&attempt==0){Thread.Sleep(350);continue;}
                    throw new InvalidOperationException(stage+"失败。请检查 ADB 连接及平板主用户的安卓客户端版本。");
                }
            }
        }
        var path=ParseApk(Query("读取安卓安装信息",Inspect));
        var hash=Query("核对安装包摘要","sha256sum < '"+path+"'").TrimEnd('\r','\n');
        if(!string.Equals(hash,trustedHash+"  -",StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("安卓安装包与此 Windows 版不匹配。请核对版本及来源。");
        // An APK update replaces the randomized install path. Check that the user
        // and installed base still match, including when polling after startup.
        var guard="[ \"$(am get-current-user)\" = 0 ] && [ \"$(pm path --user 0 "+Package+")\" = 'package:"+path+"' ] || exit 91; ";
        var run="CLASSPATH='"+path+"' ";
        const string main="app_process / dev.yunlink.dock.DockBridge ";
        string State(string verb){
            var state=Query(verb=="status"?"读取外屏控制状态":"停止外屏控制",guard+run+main+verb,verb=="status").TrimEnd('\r','\n');
            if(state!=Ready&&state!=Off)throw new InvalidOperationException("未收到平板的外屏控制状态，请检查安卓客户端版本及 ADB 授权。");
            return state;
        }
        if(action==Action.Stop){
            if(State("stop")!=Off||State("status")!=Off)
                throw new InvalidOperationException("未能确认外屏控制已停止，请检查平板内屏。");
            return "外屏控制已停止，已请求恢复内屏。请确认平板显示。";
        }
        var current=State("status");
        if(action==Action.Status)return current;
        if(action!=Action.Start)throw new ArgumentOutOfRangeException(nameof(action));
        if(current==Ready)return "平板外屏控制已启用。请在平板顶部切换模式。";
        Query("发起外屏控制",guard+run+"nohup "+main+"start </dev/null >/dev/null 2>&1 &",false);
        var elapsed=Stopwatch.StartNew();
        while(elapsed.ElapsedMilliseconds<5000){
            Thread.Sleep(180);
            if(State("status")==Ready)return "平板外屏控制已就绪。请在平板打开外接桌面并选择模式。";
        }
        throw new InvalidOperationException("平板尚未确认外屏控制已就绪。请确认 ADB 授权与系统支持后重试。");
    }
    internal static string Request(Port port,Action action,Func<bool> selected){
        bool Same()=>port?.Ready==true&&port.Epoch?.Alive==true&&!string.IsNullOrEmpty(port.Transport)&&selected();
        string Shell(string command){
            using(var adb=new AdbWire(port,CancellationToken.None,7500))return adb.Shell(command);
        }
        return Execute(action,VerifiedBuild(),Shell,Same);
    }
}
}
