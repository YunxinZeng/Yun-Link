using System;
using System.Linq;
using System.Diagnostics;
using System.Threading;
namespace DroidDesk {
class Checks {
    static void Check(bool ok,string title){if(!ok)throw new Exception(title);Console.WriteLine("PASS "+title);}
    public static void Main(string[] args) {
        LocalFileEndpoint.EnableLongPaths();
        try{Run(args);}catch(Exception e){Console.Error.WriteLine(e);Environment.ExitCode=1;}
    }
    static void Run(string[] args) {
        if(args.Length==3&&args[0]=="--dock-control"){
            var action=args[2]=="status"?DockControl.Action.Status:args[2]=="start"?DockControl.Action.Start:
                args[2]=="stop"?DockControl.Action.Stop:throw new ArgumentException("Use start, status or stop");
            var port=Bridge.Scan(true).Devices.SelectMany(d=>d.Links).Single(p=>p.Ready&&
                p.Transport==args[1]&&(p.Info.Model=="TB324ZC"||p.Emulated));
            Console.WriteLine(DockControl.Request(port,action,()=>port.Epoch?.Alive==true));
            return;
        }
        if(args.Length>=3&&args.Length<=5&&args[0]=="--pc-desk"){
            var port=Bridge.Scan(true).Devices.SelectMany(x=>x.Links).Single(x=>x.Ready&&
                x.Transport==args[1]&&(x.Info.Model=="TB324ZC"||x.Emulated));
            var stop=System.IO.Path.GetFullPath(args[2]);
            if(System.IO.File.Exists(stop))throw new Exception("Use a new stop marker");
            var profile=args.Length>=4?DesktopSize.Parse(args[3]):DesktopSize.Default;
            var resize=args.Length==5?DesktopSize.Parse(args[4]+"/160"):null;
            if(profile==null||(args.Length==5&&resize==null))throw new ArgumentException("Use WxH/dpi[/fixed] [WxH]");
            var session=WirelessDesktop.Start(port,false,profile);
            try{
                Console.WriteLine("PASS received desktop acknowledgement display="+session.DisplayId+
                    " player="+session.Window.Id+" initial="+session.Initial.Spec+" control="+session.ControlReady);
                if(!session.ControlReady)Console.WriteLine("Control unavailable: "+session.ControlNotice);
                using(var ended=new ManualResetEventSlim(false)){
                    if(resize!=null){
                        Thread.Sleep(950);
                        Console.WriteLine("Desktop before "+session.ReadSize());
                        session.ResizeWindow(resize.Width,resize.Height);
                        Thread.Sleep(2250);
                        Console.WriteLine("Desktop after "+session.ReadSize());
                    }
                    session.Watch(()=>ended.Set());
                    while(!ended.Wait(500)){
                        if(System.IO.File.Exists(stop)){session.Close();break;}
                    }
                    Check(ended.Wait(12000)&&!session.Running,"PC player exit");
                }
            }finally{session.Close();session.Window.Dispose();}
            return;
        }
        if(args.Length>=3&&args[0]=="--device"){DeviceCheck.Test(args[1],args[2],args.Length>3&&args[3]=="--large",args.Length>3&&args[3]=="--striped");return;}
        if(args.Length==3&&args[0]=="--speed"){
            var p=Bridge.Scan(true).Devices.SelectMany(x=>x.Links).Single(x=>x.Ready&&x.Transport==args[1]&&
                (x.Emulated||x.Info.Model=="TB324ZC"));
            Console.WriteLine("Model "+p.Info.Model+" · "+(p.Emulated?"emulator ADB · test ranges":p.Wifi?"wireless "+p.Info.Radio:"USB"));
            var report=SpeedProbe.Run(new AdbFileEndpoint(p){TestRanges=p.Emulated},args[2],j=>{},CancellationToken.None);
            Console.WriteLine(report);
            if(!report.Contains("双向一致")||report.Contains("清理未确认"))throw new Exception("speed test incomplete");
            return;
        }
        if(args.Length==2&&args[0]=="--nested"){Environment.ExitCode=DriveCheck.Nested(args[1]);return;}
        if(args.Length>=3&&args[0]=="--drive"){DriveCheck.Test(args[1],args[2],args.Length==4&&args[3]=="--ranges");return;}
        FileChecks.Test();
        TouchChecks.Test();
        Func<string,FoundationInfo> inspect=text=>FoundationInfo.Parse(new System.IO.MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)));
        var example="<root status_code='200'><uniqueid>demo</uniqueid><ServerCodecModeSupport>262401</ServerCodecModeSupport><FsFeatures>art,poster_variants</FsFeatures></root>";
        var host=inspect(example);
        Check(host.Formats=="H.264、HEVC、H.264 4:4:4"&&host.Features=="封面、多尺寸海报","serverinfo flags and declared capabilities");
        foreach(var xml in new[]{example.Replace("200","403"),example.Replace("262401","bad"),"<!DOCTYPE root [<!ENTITY local 'bad'>]>"+example}){
            bool refused=false;
            try{inspect(xml);}catch(System.Xml.XmlException){refused=true;}catch(System.IO.InvalidDataException){refused=true;}
            Check(refused,"reject malformed, unauthorised or DTD response");
        }
        Check(Bridge.Standard("Wi-Fi standard: 802.11be")==8&&new Info{WifiStandard=Bridge.Standard("Wi-Fi standard: 8")}.Radio=="Wi-Fi 7"&&
            new Info{WifiStandard=7}.Radio!="Wi-Fi 7"&&Bridge.Standard("Wi-Fi standard: 11ax")==6,"distinguish Android 11ad and 11be");
        var radio=new Snapshot();
        const string app="dev.androiddesk.client.parity";
        const string release="package:"+app+" versionCode:121531047";
        const string preview="package:"+app+".dock versionCode:121531047";
        Check(Bridge.DockClient("package:"+app+" versionCode:121531046\npackage:"+app+".test versionCode:222222222")==null,
            "dock rejects old client and similarly named test application");
        Check(Bridge.DockClient(release)==app&&Bridge.DockClient(release+"\r\n"+preview)==app,
            "dock accepts supported release and prefers stable when preview is also installed");
        var marketBuild=preview.Replace("121531047","121531048");
        foreach(var entry in new[]{Bridge.DockEntry.Market,Bridge.DockEntry.Files}){
            Check(Bridge.DockClient(release+"\n"+preview,entry)==null&&Bridge.DockClient(marketBuild,entry)==app+".dock"&&
                  Bridge.DockClient(preview+"\n"+release.Replace("121531047","121531048"),entry)==app,
                  entry+" accepts only an installed dock.2 or newer build");
        }
        Check(Bridge.DockAction(Bridge.DockEntry.Local)=="dev.androiddesk.action.DOCK_LOCAL" &&
              Bridge.DockAction(Bridge.DockEntry.External)=="dev.androiddesk.action.DOCK_EXTERNAL" &&
              Bridge.DockClient("package:dev.androiddesk.client.parity.dock versionCode:121531049",Bridge.DockEntry.Local)==null &&
              Bridge.DockClient("package:dev.androiddesk.client.parity.dock versionCode:121531050",Bridge.DockEntry.External)!=null,
              "explicit screen selection needs dock 4");
        Check(Bridge.DockAction(Bridge.DockEntry.Desktop)=="dev.androiddesk.action.DOCK"&&
              Bridge.DockAction(Bridge.DockEntry.Market)=="dev.androiddesk.action.DOCK_MARKET"&&
              Bridge.DockAction(Bridge.DockEntry.Files)=="dev.androiddesk.action.DOCK_FILES","dock routes use distinct fixed Android actions");
        bool badEntry=false;
        try{Bridge.DockAction((Bridge.DockEntry)101);}catch(ArgumentOutOfRangeException){badEntry=true;}
        Check(badEntry,"reject unknown dock actions");
        Check(Bridge.DockClientAtLeast(marketBuild,121531049)==null &&
              Bridge.DockClientAtLeast(marketBuild.Replace("121531048","121531049"),121531049)==app+".dock",
              "wireless desktop requires a compatible Android controller");
        Check(WirelessDesktop.ParseDisplay("[server] INFO: New display: 1920x1080/160 (id=65)")==65 &&
              WirelessDesktop.ParseDisplay("New display: 1920x1080/160 (id=0)")==0 &&
              WirelessDesktop.ParseDisplay("New display: 1920x1080/160 (id=12) garbage")==0,
              "only consume a new non-default screen from our own player");
        var wirelessDesk=new Port{Status="device",Info=new Info(),Address="192.0.2.1:5555",Transport="4",Wifi=true};
        var argsPc=WirelessDesktop.Args(wirelessDesk,false);
        Check(argsPc.Contains("--new-display=1920x1080/160")&&argsPc.Contains("--no-audio")&&
              argsPc.Contains("--no-clipboard-autosync")&&!argsPc.Contains("--display-id"),"wireless desktop cannot mirror the main screen");
        wirelessDesk.Wifi=false;
        var wide=DesktopSize.Parse("3440x1440/220");
        var fixedSize=DesktopSize.Parse("1600x1000/180/fixed");
        Check(wide.Aspect=="43 : 18"&&wide.Flex&&DesktopSize.Parse(wide.ToString()).Spec==wide.Spec&&
            !fixedSize.Flex&&DesktopSize.Parse(fixedSize.ToString()).Aspect=="16 : 10","virtual desktop shape and mode round trip");
        foreach(var bad in new[]{"0x1080/160","1920x1080/0","123x-5/160","1920x1080/160 --display-id=0",
            "65536x1/160","9x123456789/240","320x230/99999","65535x65535/160","1280x720/160/auto"})
            Check(DesktopSize.Parse(bad)==null,"reject malformed display size or injected arguments");
        var usbArgs=WirelessDesktop.Args(wirelessDesk,true,wide);
        Check(usbArgs.Contains("--new-display=3440x1440/220")&&usbArgs.Contains("--flex-display")&&
              !usbArgs.Contains("--no-audio")&&!usbArgs.Contains("--window-width")&&!usbArgs.Contains("--no-control")&&
              usbArgs.Contains("--keyboard=sdk --mouse=sdk")&&!usbArgs.Contains("--display-id"),
              "USB one-click virtual desktop uses native flexible resize and keyboard/mouse");
        var fixedArgs=WirelessDesktop.Args(wirelessDesk,false,fixedSize);
        Check(fixedArgs.Contains("--no-window-aspect-ratio-lock")&&fixedArgs.Contains("--render-fit=letterbox")&&
              !fixedArgs.Contains("--flex-display")&&fixedArgs.Contains("--new-display=1600x1000/180"),
              "resize window independently for fixed virtual display");
        bool disconnectedRejected=false;
        try{WirelessDesktop.Args(new Port{Status="offline"},true);}catch(InvalidOperationException){disconnectedRejected=true;}
        Check(disconnectedRejected,"desktop rejects an offline route");
        Check(WirelessDesktop.ParseDisplay("[server] INFO: New display: 3432x1432/220 (id=145)",wide,out var actual)==145&&
            actual.Size=="3432x1432"&&WirelessDesktop.ParseDisplay("New display: 1280x720/160 (id=42)",wide,out _)==0&&
            WirelessDesktop.ParseDisplay("fake display: 222x222/220 (id=45)",wide,out _)==0,
            "accept aligned virtual dimensions and reject another dpi or unknown record");
        DockWindowCheck.Run(Check);
        Check(Bridge.DockClient(preview+" extra")==null&&Bridge.DockClient(preview+"\n"+preview)==null&&
              Bridge.DockClient(preview+"999999999999999999")==null,"dock rejects invalid or ambiguous versions");
        bool stale=false;
        try{Bridge.OpenDock(new Port{Status="device",Info=new Info(),Transport="1"});}
        catch(Disconnected){stale=true;}
        Check(stale,"dock never falls back to an arbitrary transport");
        const string overview="0\nACTIVITY MANAGER ACTIVITIES (dumpsys activity activities)\nDisplay #0 (activities from top to bottom):\n";
        const string display="Display #4 (activities from top to bottom):\n";
        const string activity="    topResumedActivity=ActivityRecord{123 u0 "+app+".dock/com.limelight.DockDesktop t70, isEmbedded= false}\n";
        const string background="    * Hist  #0: ActivityRecord{123 u0 "+app+".dock/com.limelight.DockLinux t70, isEmbedded= false}\n";
        Bridge.DockState Inspect(string text)=>Bridge.InspectDock(text,app+".dock","0");
        Check(Inspect(overview+activity)==Bridge.DockState.Desktop&&Inspect(overview+activity.Replace("DockDesktop","DeskHome"))==Bridge.DockState.Home,
            "dock verifies the local activity without requiring a task on an external display");
        foreach(Bridge.DockEntry entry in Enum.GetValues(typeof(Bridge.DockEntry))){
            // Local and External route to the same DockDesktop activity. This parser
            // only attests the tablet activity, never the physical output.
            var top=(entry==Bridge.DockEntry.Local||entry==Bridge.DockEntry.External)?activity:activity.Replace("DockDesktop","Dock"+entry);
            Check(Bridge.DockReached(entry,Inspect(overview+top+activity))&&
                  !Bridge.DockReached(entry,Inspect(overview+activity.Replace("DockDesktop","DeskHome")+top))&&
                  !Bridge.DockReached(entry,Inspect(overview+display+top)),entry+" accepts only its topmost local activity");
            foreach(Bridge.DockEntry other in Enum.GetValues(typeof(Bridge.DockEntry)))
                if(other!=entry)Check(Bridge.DockReached(entry,Inspect(overview+activity.Replace("DockDesktop","Dock"+other)))==
                    (other==Bridge.DockEntry.Desktop&&(entry==Bridge.DockEntry.Local||entry==Bridge.DockEntry.External)),
                    "verify "+entry+" mapping against "+other);
        }
        Check(Inspect(overview+display+activity)==Bridge.DockState.Idle&&Inspect(overview+activity.Replace("u0 ","u1 "))==Bridge.DockState.Idle&&
              Inspect(overview+activity.Replace(".dock/",".dock.test/"))==Bridge.DockState.Idle,"dock ignores other displays, users and packages");
        Check(Inspect(overview+activity+display+background)==Bridge.DockState.Guest&&Inspect(overview+activity.Replace("DockDesktop","DockGuest"))==Bridge.DockState.Guest,
            "dock protects both background Linux and foreground VM activities");
        Check(Inspect(overview.Replace("0\n","1\n")+activity)==Bridge.DockState.Unknown&&Inspect("0\n")==Bridge.DockState.Unknown&&
              Inspect(overview+overview)==Bridge.DockState.Unknown,"dock refuses changed users or missing and ambiguous display headers");
        Console.WriteLine("PC radio "+radio.WirelessMode+" "+radio.WirelessLink+" "+radio.WirelessInfo);
        var ports=Bridge.ParseList("List of devices attached\nusbA device model:Tablet\n192.168.10.2:30001 device model:Tablet\nusbB unauthorized\nemulator-5554 device model:Pixel\nusbC offline\n");
        for(int i=0;i<2;i++)ports[i].Info=new Info{Serial="usbA"};
        var list=Bridge.Group(ports);
        Check(list.Count==4 && list.First().Links.Count==2 && list.First().Route(false).Wifi&&!list.First().Route(true).Wifi,"merge wifi/usb, prefer wireless, keep unrelated devices");
        Check(ports[2].Status=="unauthorized" && ports[3].Emulated && !ports[4].Ready,"USB auth, emulator and offline states");
        var d=Bridge.ParseServices("studio-xyz\t_adb-tls-pairing._tcp\t192.168.1.66:40001\nadb-X-id _adb-tls-connect._tcp. 192.168.1.66:40002\nbad _adb-tls-connect._tcp not:an:address\n");
        Check(d.Count==2&&d[0].Pair&&!d[1].Pair,"separate pairing and connection ports");
        var alias="adb-TEST-id (2)";
        var wireless=alias+"._adb-tls-connect._tcp";
        var aliasPorts=Bridge.ParseList(wireless+" device model:Tablet transport_id:18\nusb-1 device model:Tablet transport_id:19\n"+
            "adb-TEST-id (2) --foo device transport_id:20\nadb-TEST-id (x)._adb-tls-connect._tcp device transport_id:21");
        Check(aliasPorts.Count==2&&aliasPorts[0].Wifi&&aliasPorts[0].Address==wireless&&aliasPorts[0].Pinned=="-t 18 "&&
              Bridge.Target(wireless)=="-s \""+wireless+"\" ","numbered mDNS transport, pinned ID and quoted serial");
        foreach(var p in aliasPorts)p.Info=new Info{Serial="TEST"};
        Check(Bridge.Group(aliasPorts).Single().Links.Count==2,"numbered Wi-Fi and authorized USB belong to one device");
        var renamed=Bridge.ParseServices(alias+"\t_adb-tls-connect._tcp\t192.168.1.66:40003\nadb-X (2) extra _adb-tls-connect._tcp 192.168.1.66:50000");
        Check(renamed.Count==1&&renamed[0].Name==alias&&Bridge.PairedService(renamed,"192.168.1.66:","adb-TEST-id")==renamed[0],"DNS conflict suffix keeps the paired GUID");
        Check(Bridge.PairedService(renamed,"192.168.1.6:","adb-TEST-id")==null&&
              Bridge.PairedService(renamed,"192.168.1.66:","adb-OTHER-id")==null&&
              Bridge.PairedService(d.Concat(renamed),"192.168.1.66:","")==null,"never choose a different GUID, host or ambiguous port");
        Check(AdbDiscovery.Resolve("studio-bad._adb-tls-connect",true)==null&&AdbDiscovery.Resolve("studio-abcdef1234567890",false)==null,"DNS query restricted to expected service names");
        Check(Bridge.Endpoint(" 192.168.1.66 ： 40002 ")=="192.168.1.66:40002"&&
              Bridge.Endpoint("[fd00::cafe]：40003")=="[fd00::cafe]:40003","normalize pasted full-width endpoint separators");
        Check(Bridge.ConnectError("Socket 10061").Contains("拒绝")&&Bridge.ConnectError("10060").Contains("超时")&&
              Bridge.ConnectError("failed to authenticate").Contains("认证"),"distinct refused, unreachable and authentication guidance");
        var phone=new Info{Api=33,Serial="PHONE",DebugStateKnown=true,Ip="192.168.1.66",SameLan=false};
        var usbPhone=new Port{Info=phone,Address="PHONE",Status="device",Transport="21"};
        var waiting=new PairedOffline("adb-PHONE-abc");
        Check(!new PairedOffline("adb-PHONE-2-abc").Matches(usbPhone),"similar serial prefix must not match the new phone");
        Check(waiting.Online(aliasPorts.Concat(new[]{usbPhone}))==null&&waiting.Matches(usbPhone)&&
              !waiting.Service(alias)&&waiting.Service("adb-PHONE-abc (2)"),"tablet and USB cannot satisfy pending phone pairing");
        var wirelessPhone=new Port{Info=phone,Address="adb-PHONE-abc._adb-tls-connect._tcp",Wifi=true,Status="device",Transport="22"};
        Check(Bridge.TransportService(wirelessPhone)=="adb-PHONE-abc"&&Bridge.TransportService(usbPhone)==null&&
              Bridge.TransportService(aliasPorts[0])==alias,"retain authorized TLS identity after mDNS expires without caching an invented port");
        Check(waiting.Online(aliasPorts.Concat(new[]{usbPhone,wirelessPhone}))==wirelessPhone,"late phone wireless arrival matched by authenticated identity");
        Check(Bridge.UsbHint(phone).Contains("网段")&&Bridge.UsbHint(phone).Contains("关闭")&&Bridge.UsbEndpoint(usbPhone)==null,"USB shows simultaneous subnet mismatch and disabled debugging");
        phone.SameLan=true;
        Check(Bridge.UsbHint(phone).Contains("关闭")&&Bridge.UsbEndpoint(usbPhone)==null,"USB shows wireless debugging off");
        phone.Wireless=true;
        Check(Bridge.UsbHint(phone).Contains("连接端口")&&Bridge.UsbEndpoint(usbPhone)==null,"no guessed port on devices hiding the TLS property");
        phone.TlsPort=40004;
        Check(Bridge.UsbEndpoint(usbPhone)=="192.168.1.66:40004"&&Bridge.UsbEndpoint(wirelessPhone)==null,"use live USB-reported TLS port on the same subnet");
        phone.SameLan=false;
        Check(Bridge.UsbEndpoint(usbPhone)==null,"no automatic USB dial across subnets");
        var local=System.Net.IPAddress.Parse("192.168.1.66");var mask=System.Net.IPAddress.Parse("255.255.255.128");
        Check(Bridge.InSubnet(System.Net.IPAddress.Parse("192.168.1.67"),local,mask)&&
              !Bridge.InSubnet(System.Net.IPAddress.Parse("192.168.1.194"),local,mask)&&
              !Bridge.InSubnet(local,local,mask),"adapter mask rather than fixed /24 or self");
        foreach(var s in new[]{"abc:123","127.0.0.1:0","192.168.0.1:65536","10.0.0.1:33&echo"}){bool rejected=false;try{Bridge.Endpoint(s);}catch{rejected=true;}Check(rejected,"reject malformed endpoint");}
        var data=Bridge.Scan(true);
        if(args.Length==1&&args[0]=="--resolve"){
            var active=data.Devices.SelectMany(x=>x.Links).Where(x=>x.Ready&&x.Wifi).ToArray();
            var live=data.Services.Where(x=>!x.Pair&&active.Any(p=>p.Address==x.Name+"._adb-tls-connect._tcp")).ToArray();
            Check(live.Length>0,"live ADB mDNS service");
            foreach(var service in live){
                var exact=AdbDiscovery.Resolve(service.Name,false);
                Check(exact!=null&&exact.Address==service.Address,"Windows DNS-SD matches live authorized transport endpoint");
            }
        }
        foreach(var p in data.Devices)Console.WriteLine("device state={0} model={1} USB={2} WLAN={3} emulator={4}",p.Status,p.Info?.Model,p.Wired!=null&&!p.Wired.Emulated,p.Wireless!=null,p.Wired?.Emulated==true);
    }
}
}
