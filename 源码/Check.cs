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
