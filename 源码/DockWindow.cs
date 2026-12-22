using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace DroidDesk {
// Explicit ADB actions only. No system service, persistent setting or default-display fallback.
internal static class DockWindow {
    internal const string Help="wm shell help";
    internal const string Move="wm shell desktopmode moveTaskOutOfDesk ";
    internal const string Top="am get-current-user; "+
        "dumpsys display | grep -E 'mViewports=|mBaseDisplayInfo=.*type EXTERNAL'; "+
        "dumpsys window policy | grep -E '^ +(showing|inputRestricted|screenState|interactiveState)='; "+
        "dumpsys activity activities | grep -E '^Display #|^  Display: mDisplayId=|^ +topResumedActivity=|^  m(CurrentFocus|FocusedApp|Sleeping)=|^ +[*] Task[{].*visible=true |^ +m(KeyguardShowing|AodShowing)='";
    internal const string Homes="cmd package query-activities --components --user current -a android.intent.action.MAIN -c android.intent.category.HOME && "+
        "cmd package query-activities --components --user current -a android.intent.action.MAIN -c android.intent.category.SECONDARY_HOME";
    const string ThirdParty="pm list packages -3 -e -U --user current ";
    const string DroidDeck="com.droiddeck.launcher";
    internal sealed class Target {
        internal string Screen,Name,Record,Window,Package,Component,Mode,TaskToken;
        internal int DisplayId,Task,Uid;
        internal bool SameTask(Target other)=>other!=null&&Screen==other.Screen&&Name==other.Name&&Task==other.Task&&
            Uid==other.Uid&&Package==other.Package&&TaskToken==other.TaskToken;
        internal string Prompt=>"将外屏 “"+Name+"” 上的前台窗口切到全屏？\n\n应用包  "+Package+"\n外接屏  #"+DisplayId+"    任务  #"+Task+
            (Package==DroidDeck?"\n这是 DroidDeck 的应用窗口，已排除它的桌面启动器。":"")+
            "\n\n只调整这一个窗口。全屏切换可能使应用重新载入，请先保存工作。";
    }
    static bool Supported(string help){
        bool desktop=false;
        foreach(var line in help.Split('\n')){
            if(Regex.IsMatch(line,@"^    \S"))desktop=line.Trim()=="desktopmode";
            if(desktop&&line.Trim()=="moveTaskOutOfDesk <taskId>")return true;
        }
        return false;
    }
    static string Expand(string package,string activity)=>activity.StartsWith(".",StringComparison.Ordinal)?package+activity:activity;
    internal static Target Parse(string snapshot){
        var rows=snapshot.Trim().Replace("\r","").Split('\n');
        if(!int.TryParse(rows[0],NumberStyles.None,CultureInfo.InvariantCulture,out var user))return null;
        foreach(var key in new[]{"showing=false","inputRestricted=false","screenState=SCREEN_STATE_ON",
            "interactiveState=INTERACTIVE_STATE_AWAKE","mKeyguardShowing=false","mAodShowing=false"}){
            var prefix=key.Substring(0,key.IndexOf('=')+1);
            if(rows.Count(x=>x.TrimStart().StartsWith(prefix,StringComparison.Ordinal))!=1||
               !rows.Any(x=>x.Trim()==key))return null;
        }
        var views=Regex.Matches(snapshot,@"DisplayViewport\{type=EXTERNAL, valid=true, isActive=true, displayId=([1-9][0-9]*), uniqueId='local:([0-9]+)', physicalPort=[0-9]+,");
        if(views.Count!=1||!int.TryParse(views[0].Groups[1].Value,out int display))return null;
        var labels=Regex.Matches(snapshot,@"mBaseDisplayInfo=DisplayInfo\{""([^""\p{C}]{1,96})"", displayId "+display+
            @", [^\r\n]*type EXTERNAL, uniqueId ""local:"+views[0].Groups[2].Value+@"""").Cast<Match>()
            .Select(m=>m.Groups[1].Value.Trim()).Distinct().ToArray();
        if(labels.Length!=1||labels[0].Length==0)return null;

        // The activity stack and per-display window section must agree. A task can
        // also appear under "Display areas" later, so never combine those sections.
        bool stack=false,focus=false,awake=false;
        string record=null,focused=null,window=null;
        var tasks=new List<string>();
        int stacks=0,windows=0;
        foreach(var row in rows){
            if(row.StartsWith("Display #",StringComparison.Ordinal)){
                stack=row=="Display #"+display+" (activities from top to bottom):";
                if(stack)stacks++;
                focus=false;continue;
            }
            if(row.StartsWith("  Display: mDisplayId=",StringComparison.Ordinal)){
                focus=Regex.IsMatch(row,@"^  Display: mDisplayId="+display+@"(?: |$)");
                if(focus)windows++;
                stack=false;continue;
            }
            var text=row.Trim();
            if(stack&&text.StartsWith("* Task{"))tasks.Add(text);
            // Each root task can resume an activity on this screen, including the
            // underlying OEM launcher. Only the topmost may match both focus records.
            if(stack&&record==null&&text.StartsWith("topResumedActivity=")){
                record=text.Substring(text.IndexOf('=')+1);
            }
            if(focus&&text.StartsWith("mFocusedApp=")){
                if(focused!=null)return null;
                focused=text.Substring(text.IndexOf('=')+1);
            }
            if(focus&&text.StartsWith("mCurrentFocus=")){
                if(window!=null)return null;
                window=text;
            }
            if(focus&&text.StartsWith("mSleeping=false "))awake=true;
        }
        if(stacks!=1||windows!=1||record==null||record!=focused||window==null||!awake)return null;
        var foreground=Regex.Match(record,@"^ActivityRecord\{[a-fA-F0-9]+ u"+user+
            @" ([A-Za-z][A-Za-z0-9_]*(?:\.[A-Za-z][A-Za-z0-9_]*)+)/([.A-Za-z0-9_$]+) t([1-9][0-9]*), isEmbedded= false\}$");
        if(!foreground.Success||!int.TryParse(foreground.Groups[3].Value,out int number))return null;
        var app=foreground.Groups[1].Value;
        if(app.StartsWith("dev.androiddesk.client.",StringComparison.Ordinal)||app.StartsWith("com.android.",StringComparison.Ordinal))return null;
        var component=Expand(app,foreground.Groups[2].Value);
        var front=Regex.Match(window,@"^mCurrentFocus=Window\{[a-fA-F0-9]+ u"+user+" "+Regex.Escape(app)+@"/([.A-Za-z0-9_$]+)\}$");
        if(!front.Success)return null;
        var windowClass=Expand(app,front.Groups[1].Value);
        if(app==DroidDeck){
            // The observed launcher alias and its target are both ordinary app activities.
            bool Ordinary(string name)=>name==DroidDeck+".MainActivity"||name==DroidDeck+".FrontEndActivity";
            if(!Ordinary(component)||!Ordinary(windowClass))return null;
        }else if(windowClass!=component)return null;
        var current=tasks.Where(x=>x.Contains(" #"+number+" ")).ToArray();
        if(current.Length!=1)return null;
        var owner=Regex.Match(current[0],@"^\* Task\{([a-fA-F0-9]+) #"+number+@" type=standard A=([0-9]+):"+Regex.Escape(app)+
            @" U="+user+@" (?:rootTaskId=[0-9]+ )?visible=true visibleRequested=true mode=(freeform|fullscreen) ");
        if(!owner.Success||!int.TryParse(owner.Groups[2].Value,out int uid)||uid/100000!=user||uid%100000<10000)return null;
        return new Target{DisplayId=display,Screen=views[0].Value,Name=labels[0],Record=record,Task=number,TaskToken=owner.Groups[1].Value,
            Uid=uid,Window=window,Package=app,Component=component,Mode=owner.Groups[3].Value};
    }
    static bool Allowed(Target target,string homes,string packages){
        if(packages.Split('\n').Count(x=>x.Trim()=="package:"+target.Package+" uid:"+target.Uid)!=1)return false;
        bool homeKnown=false;
        foreach(var line in homes.Split('\n')){
            var text=line.Trim();
            if(text==""||text=="No activities found")continue;
            var parts=text.Split('/');
            if(parts.Length!=2||parts[0].Length==0||parts[1].Length==0)return false;
            homeKnown=true;
            if(parts[0]==target.Package){
                var home=Expand(parts[0],parts[1]);
                if(target.Package!=DroidDeck||target.Component==home||home==DroidDeck+".MainActivity"||home==DroidDeck+".FrontEndActivity")return false;
            }
        }
        return homeKnown;
    }
    internal static string Execute(Func<string,string> shell,Func<Target,bool> confirm,Func<bool> selected){
        if(!selected())throw new Disconnected();
        if(!Supported(shell(Help)))return "设备不支持将外屏窗口移出系统桌面。";
        var first=Parse(shell(Top));
        if(first==null)return "请解锁设备，仅连接一台实体外屏，并选中第三方应用的普通窗口。";
        return Adjust(shell,first,confirm,selected);
    }
    static string Adjust(Func<string,string> shell,Target first,Func<Target,bool> confirm,Func<bool> selected,Func<bool> pending=null){
        if(!Allowed(first,shell(Homes),shell(ThirdParty+first.Package)))return "无法确认普通第三方应用，系统和启动器窗口不会调整。";
        if(first.Mode=="fullscreen")return "外屏前台应用已全屏。";
        if(!selected()||!confirm(first))return "已取消，窗口保持原状。";
        if(!selected()||!Allowed(first,shell(Homes),shell(ThirdParty+first.Package)))throw new Disconnected();
        if(pending!=null&&!pending())return "底座请求已失效，窗口保持原状。";
        var next=Parse(shell(Top));
        if(!first.SameTask(next)||first.Record!=next.Record||first.Window!=next.Window||next.Mode!="freeform"||!selected())
            return "外屏、设备或前台窗口已改变，未执行全屏。";
        // Only the successfully parsed positive task ID is accepted. Never retry a move.
        shell(Move+next.Task.ToString(CultureInfo.InvariantCulture));
        for(int i=0;i<3;i++){
            Thread.Sleep(200);
            var observed=Parse(shell(Top));
            if(next.SameTask(observed)){
                if(observed.Mode=="fullscreen")return "已确认外屏前台应用全屏。";
                if(i==2)return "已发送一次全屏请求，未能确认全屏。当前仍为自由窗口。";
            }
        }
        return "已发送一次全屏请求，未能确认窗口进入全屏。请查看外屏。";
    }
    // Called serially by the WPF window while the user has explicitly opted in.
    // The provider is a short-lived hint only: its package is never run as a command.
    internal sealed class Automatic {
        readonly Func<string,string> shell;
        readonly string query,user;
        readonly HashSet<string> handled=new HashSet<string>(StringComparer.Ordinal);
        const string Prefix="Row: 0 request=";
        static readonly Regex Pattern=new Regex(@"\A([0-9a-f]{32})-([1-9][0-9]{0,9})-([A-Za-z][A-Za-z0-9_]*(?:[.][A-Za-z][A-Za-z0-9_]*)+)\z");
        internal Automatic(Func<string,string> shell){
            this.shell=shell;
            if(!Supported(shell(Help)))throw new InvalidOperationException("本机系统不支持调整外屏窗口。");
            user=shell("am get-current-user").Trim();
            if(!Regex.IsMatch(user,@"\A(?:0|[1-9][0-9]{0,5})\z"))throw new Disconnected();
            var app=Bridge.DockClient(shell("pm list packages --user "+user+" --show-versioncode -e dev.androiddesk.client.parity"),Bridge.DockEntry.Market);
            if(app==null)throw new InvalidOperationException("请在安卓端安装支持自动全屏的 Yun Link 1.4.0。");
            var owner=shell("dumpsys package "+app+" | grep -F -A1 '["+app+".window]:'");
            if(!Regex.IsMatch(owner,@"(?m)^\s*Provider\{[a-fA-F0-9]+ "+Regex.Escape(app)+@"/com\.limelight\.DockWindowRequests\}\s*$"))
                throw new InvalidOperationException("未找到 Yun Link 的外屏请求组件，请更新安卓端。");
            query="am get-current-user; content query --user "+user+" --uri content://"+app+".window/pending";
            var stale=Pending();
            if(stale!=null)handled.Add(stale.Groups[1].Value);
        }
        Match Pending(){
            var lines=shell(query).Trim().Replace("\r","").Split('\n');
            if(lines.Length!=2||lines[0]!=user||!lines[1].StartsWith(Prefix,StringComparison.Ordinal))throw new Disconnected();
            var value=lines[1].Substring(Prefix.Length);
            if(value=="none")return null;
            var match=Pattern.Match(value);
            if(value.Length>320||!match.Success||!int.TryParse(match.Groups[2].Value,out _))
                throw new InvalidDataException("底座请求无效");
            return match;
        }
        internal string Poll(Func<bool> selected){
            if(!selected())throw new Disconnected();
            var request=Pending();
            if(request==null||handled.Contains(request.Groups[1].Value))return null;
            var first=Parse(shell(Top));
            if(first==null||first.Package!=request.Groups[3].Value||
               first.DisplayId.ToString(CultureInfo.InvariantCulture)!=request.Groups[2].Value||
               (first.Uid/100000).ToString(CultureInfo.InvariantCulture)!=user)return null;
            // Consume before any potential side effect, including ambiguous shell timeouts.
            handled.Add(request.Groups[1].Value);
            return Adjust(shell,first,_=>true,selected,()=>Pending()?.Value==request.Value);
        }
    }
    internal static string Request(Port target,Func<Target,bool> confirm,Func<bool> selected){
        try{
            return Execute(command=>{
                using(var wire=new AdbWire(target,CancellationToken.None,4000))return wire.Shell(command);
            },confirm,selected);
        }catch(Disconnected){throw;}
        catch(Exception ex)when(ex is IOException||ex is System.Net.Sockets.SocketException||ex is UnauthorizedAccessException){
            throw new IOException("无法确认外屏状态，请检查设备连接和窗口模式。");
        }
    }
}
}
