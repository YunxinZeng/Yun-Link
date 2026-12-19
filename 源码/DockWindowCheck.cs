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
    }
    static void Automatic(Action<bool,string> check){
        const string client="dev.androiddesk.client.parity.dock";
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
