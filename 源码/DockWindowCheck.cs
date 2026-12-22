using System;

namespace DroidDesk {
// Synthetic snapshots only. No command in these cases reaches an Android device.
internal static class DockWindowCheck {
    const string Package="com.droiddeck.launcher";
    const string Record="ActivityRecord{123 u0 "+Package+"/.MainActivity t78, isEmbedded= false}";
    const string View="DisplayViewport{type=EXTERNAL, valid=true, isActive=true, displayId=17, uniqueId='local:123', physicalPort=21, orientation=0}";
    const string Snapshot="0\n  mViewports=["+View+"]\n"+
        "    mBaseDisplayInfo=DisplayInfo{\"DEMO\", displayId 17, FLAG_PRESENTATION, type EXTERNAL, uniqueId \"local:123\", app 3400 x 1400}\n"+
        "  showing=false\n  inputRestricted=false\n  screenState=SCREEN_STATE_ON\n  interactiveState=INTERACTIVE_STATE_AWAKE\n"+
        "Display #0 (activities from top to bottom):\nDisplay #17 (activities from top to bottom):\n"+
        "    * Task{abc #78 type=standard A=10814:"+Package+" U=0 rootTaskId=36 visible=true visibleRequested=true mode=freeform translucent=false sz=1}\n"+
        "      topResumedActivity="+Record+"\n  Display: mDisplayId=0\n  Display: mDisplayId=17 (organized)\n"+
        "  mSleeping=false mAllSleepTokens=[]\n  mCurrentFocus=Window{ffe u0 "+Package+"/"+Package+".MainActivity}\n"+
        "  mFocusedApp="+Record+"\n    mKeyguardShowing=false\n    mAodShowing=false\n";
    const string HomeList="com.sample.shell/.HomeActivity\n"+Package+"/.HomeActivity";
    const string Commands="    desktopmode\n       moveTaskOutOfDesk <taskId>";
    const string Installed="package:"+Package+" uid:10814";
    public static void Run(Action<bool,string> check){
        var parsed=DockWindow.Parse(Snapshot);
        var launcher="  * Task{ee #72 type=undefined U=0 visible=true visibleRequested=true mode=fullscreen }\n"+
            "    topResumedActivity=ActivityRecord{456 u0 com.example.launcher/.HomeActivity t72, isEmbedded= false}\n";
        check(DockWindow.Parse(Snapshot.Replace("  Display: mDisplayId=0",launcher+"  Display: mDisplayId=0"))?.Task==78&&
            DockWindow.Parse(Snapshot.Replace("    * Task{abc",launcher+"    * Task{abc"))==null,
            "ZUI secondary home behind the focused app never substitutes for the top task");
        check(parsed!=null&&parsed.Mode=="freeform"&&parsed.DisplayId==17&&parsed.Task==78&&parsed.Prompt.Contains("DEMO")&&
            parsed.Prompt.Contains(Package)&&parsed.Prompt.Contains("DroidDeck"),"external screen, app, task and special launcher disclosure");
        foreach(var change in new[]{
            new[]{"type=EXTERNAL","type=INTERNAL"},new[]{"type=EXTERNAL","type=VIRTUAL"},new[]{"isActive=true","isActive=false"},
            new[]{"displayId=17","displayId=0"},new[]{"local:123'","local:124'"},new[]{View,View+", "+View},
            new[]{"showing=false","showing=true"},new[]{"mKeyguardShowing=false","mKeyguardShowing=true"},
            new[]{"mSleeping=false","mSleeping=true"},new[]{"mAodShowing=false","mAodShowing=true"},
            new[]{"mFocusedApp="+Record,"mFocusedApp=null"},new[]{"u0 ","u20 "},new[]{"mode=freeform","mode=pinned"},
            new[]{"type=standard","type=home"},new[]{"visible=true","visible=false"},new[]{" t78"," t0"},
            new[]{".MainActivity",".HomeActivity"},new[]{"isEmbedded= false","isEmbedded= true"},
            new[]{"A=10814:","A=1000:"},new[]{"Display #17 ","Display #18 "},new[]{"mDisplayId=17","mDisplayId=19"}}){
            check(DockWindow.Parse(Snapshot.Replace(change[0],change[1]))==null,"external window refuses "+change[1]);
        }
        void Scenario(string name,bool accepted,bool expectMove,string after,string homes=HomeList,string installed=Installed,
                      string help=Commands,bool showPrompt=true,string before=Snapshot,bool verify=true){
            int snapshots=0,commands=0,prompts=0;
            string Fake(string command){
                if(command==DockWindow.Help)return help;
                if(command==DockWindow.Top){
                    snapshots++;
                    return snapshots==1?before:snapshots==2||!verify?after:after.Replace("freeform","fullscreen");
                }
                if(command==DockWindow.Homes)return homes;
                if(command=="pm list packages -3 -e -U --user current "+Package)return installed;
                if(command==DockWindow.Move+"78"){commands++;return "";}
                throw new Exception("Unexpected query");
            }
            string status=DockWindow.Execute(Fake,task=>{prompts++;return accepted;},()=>true);
            check(prompts==(showPrompt?1:0)&&commands==(expectMove?1:0)&&
                  (expectMove?status.Contains(verify?"已确认":"未能确认"):!status.Contains("已确认")),name);
        }
        Scenario("single confirmed task move verified",true,true,Snapshot);
        Scenario("single request and honest readback when mode did not change",true,true,Snapshot,verify:false);
        Scenario("cancel never moves a window",false,false,Snapshot);
        Scenario("reject changed foreground record",true,false,Snapshot.Replace("ActivityRecord{123","ActivityRecord{124"));
        Scenario("reject changed display",true,false,Snapshot.Replace("local:123","local:890"));
        Scenario("reject changed mode before confirmation",true,false,Snapshot.Replace("freeform","fullscreen"));
        Scenario("reject home aliases",true,false,Snapshot,homes:HomeList.Replace("HomeActivity","MainActivity"),showPrompt:false);
        Scenario("reject apps missing from installed third-party clients",true,false,Snapshot,installed:"",showPrompt:false);
        Scenario("unsupported firmware is read-only",true,false,Snapshot,help:"unsupported",showPrompt:false);
        Scenario("already fullscreen needs no action",true,false,Snapshot,before:Snapshot.Replace("freeform","fullscreen"),showPrompt:false);
        Automatic(check);
        Control(check);
    }
    static void Control(Action<bool,string> check){
        const string path="/data/app/~~a_b-c==/"+DockControl.Package+"-xyz0123==/base.apk";
        const string package="package:"+DockControl.Package+" versionCode:121531057";
        const string snapshot="0\n"+package+"\npackage:"+path+"\n";
        var trusted=new string('a',64);
        check(DockControl.ParseApk(snapshot)==path,"accept unambiguous Yun Link 1.4 base path");
        foreach(string invalid in new[]{
            snapshot.Replace("0\n","9\n"),snapshot.Replace("121531057","121531055"),
            snapshot.Replace(".parity",".parity.dock"),snapshot.Replace(".parity",""),
            snapshot+"package:"+path+"\n",snapshot.Replace("base.apk","base.apk;exit 1"),
            snapshot.Replace("/base.apk","/../base.apk"),snapshot.Replace("/data/app/","/sdcard/"),
            snapshot.Replace("==/base.apk","=='/base.apk"),snapshot.Replace("==/base.apk","==\n/base.apk")}){
            bool rejected=false;
            try{DockControl.ParseApk(invalid);}catch(InvalidOperationException){rejected=true;}
            check(rejected,"reject changed user, stale build or unsafe APK path");
        }
        var installed=trusted;
        bool ready=false,selected=true,revoke=false;
        int starts=0,stops=0,status=0;
        string Shell(string script){
            if(script==DockControl.Inspect)return snapshot;
            if(script=="sha256sum < '"+path+"'"){
                if(revoke)selected=false;
                return installed+"  -\n";
            }
            if(!script.Contains("am get-current-user")||!script.Contains("pm path --user 0 "+DockControl.Package)||
               !script.Contains("CLASSPATH='"+path+"'")||!script.Contains("app_process / dev.yunlink.dock.DockBridge "))
                throw new Exception("missing command guard");
            if(script.EndsWith(" status")){status++;return ready?DockControl.Ready:DockControl.Off;}
            if(script.EndsWith(" stop")){stops++;ready=false;return DockControl.Off;}
            if(script.EndsWith(" start </dev/null >/dev/null 2>&1 &")&&script.Contains("nohup ")){
                starts++;ready=true;return "";
            }
            throw new Exception("unexpected control action");
        }
        string Call(DockControl.Action action)=>DockControl.Execute(action,trusted,Shell,()=>selected);
        var invalidPin=false;
        try{DockControl.Execute(DockControl.Action.Start,"",Shell,()=>true);}catch(InvalidOperationException){invalidPin=true;}
        check(invalidPin&&starts+stops+status==0,"no external code execution without an embedded APK pin");
        installed=new string('b',64);
        bool failed=false;
        try{Call(DockControl.Action.Start);}catch(InvalidOperationException){failed=true;}
        check(failed&&starts+stops+status==0,"mismatched APK never reaches app_process");
        installed=trusted;revoke=true;failed=false;
        try{Call(DockControl.Action.Start);}catch(Disconnected){failed=true;}
        check(failed&&starts+stops+status==0,"stop on transport change during hash verification");
        selected=true;revoke=false;
        check(Call(DockControl.Action.Status)==DockControl.Off&&starts+stops==0,"status query does not start control");
        check(Call(DockControl.Action.Start).Contains("就绪")&&starts==1&&status==3,"verify helper readiness after start");
        check(Call(DockControl.Action.Start).Contains("已启用")&&starts==1,"never start a duplicate helper");
        check(Call(DockControl.Action.Stop).Contains("已停止")&&stops==1&&!ready&&status==5,
            "request stop and verify helper status independently");
        string Ambiguous(string script)=>script.EndsWith(" status")?DockControl.Ready+"\n"+DockControl.Off:Shell(script);
        failed=false;
        try{DockControl.Execute(DockControl.Action.Start,trusted,Ambiguous,()=>true);}catch(InvalidOperationException){failed=true;}
        check(failed&&starts==1&&stops==1,"refuse ambiguous service status");
        int attempts=0;
        string Cold(string script){
            if(script.EndsWith(" status")&&++attempts==1)throw new System.IO.IOException();
            return Shell(script);
        }
        check(DockControl.Execute(DockControl.Action.Status,trusted,Cold,()=>true)==DockControl.Off&&
            attempts==2&&starts==1&&stops==1,"retry a cold provider read once without running a mutating command");
        attempts=0;failed=false;
        string Interrupted(string script){
            if(script.EndsWith(" stop")){attempts++;throw new System.IO.IOException();}
            return Shell(script);
        }
        try{DockControl.Execute(DockControl.Action.Stop,trusted,Interrupted,()=>true);}
        catch(InvalidOperationException ex){failed=ex.Message.Contains("停止外屏控制");}
        check(failed&&attempts==1,"report the failed operation without repeating it");
    }
    static void Automatic(Action<bool,string> check){
        const string client=DockControl.Package;
        const string query="am get-current-user; content query --user 0 --uri content://"+client+".window/pending";
        const string nonce="0a1b2c3d4e5f67890a1b2c3d4e5f6789";
        const string request=nonce+"-17-"+Package;
        string value="none",user="0",owner=client;
        int commands=0,reads=0;
        bool revoke=false;
        string Shell(string command){
            if(command==DockWindow.Help)return Commands;
            if(command=="am get-current-user")return "0";
            if(command=="pm list packages --user 0 --show-versioncode -e dev.androiddesk.client.parity")
                return "package:"+client+" versionCode:121531048";
            if(command=="dumpsys package "+client+" | grep -F -A1 '["+client+".window]:'")
                return "  ["+client+".window]:\n    Provider{ab12 "+owner+"/com.limelight.DockWindowRequests}\n";
            if(command==query)return user+"\nRow: 0 request="+value+"\n";
            if(command==DockWindow.Top){
                reads++;
                return commands==0?Snapshot:Snapshot.Replace("freeform","fullscreen");
            }
            if(command==DockWindow.Homes)return HomeList;
            if(command=="pm list packages -3 -e -U --user current "+Package){
                if(revoke)value="none";
                return Installed;
            }
            if(command==DockWindow.Move+"78"){commands++;return "";}
            throw new Exception("Unexpected automatic mode query");
        }
        DockWindow.Automatic New()=>new DockWindow.Automatic(Shell);
        var session=New();
        check(session.Poll(()=>true)==null&&reads==0,"no automatic task inspection without a request");
        value=request;
        var reopened=New();
        check(reopened.Poll(()=>true)==null&&reads==0,"automatic mode ignores requests predating opt-in");
        value=nonce+"-19-"+Package;
        check(session.Poll(()=>true)==null&&commands==0,"automatic mode rejects a different screen");
        value=nonce+"-17-com.example.app";
        check(session.Poll(()=>true)==null&&commands==0,"automatic mode rejects a different app");
        value=request;
        check(session.Poll(()=>true).Contains("已确认")&&commands==1,"automatic mode verifies a single requested task");
        check(session.Poll(()=>true)==null&&commands==1,"automatic mode consumes the nonce exactly once");
        commands=0;value="none";session=New();value=request;revoke=true;
        check(session.Poll(()=>true).Contains("已失效")&&commands==0,"automatic request revoked before final check");
        revoke=false;user="9";
        bool refused=false;
        try{session.Poll(()=>true);}catch(Disconnected){refused=true;}
        check(refused,"stop polling after Android user switch");
        user="0";owner="com.example.untrusted";refused=false;
        try{New();}catch(InvalidOperationException){refused=true;}
        check(refused,"reject unexpected content provider owner");
        owner=client;
        foreach(var invalid in new[]{request+"; id",nonce+"-0-"+Package,nonce.ToUpperInvariant()+"-17-"+Package,
            request+"\nRow: 1 request=none",request.Substring(1)}){
            refused=false;value=invalid;
            try{New();}catch(Exception ex)when(ex is System.IO.InvalidDataException||ex is Disconnected){refused=true;}
            check(refused&&commands==0,"malformed or ambiguous content result rejected");
        }
    }
}
}
