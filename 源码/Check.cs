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
        foreach(var s in new[]{"abc:123","127.0.0.1:0","192.168.0.1:65536","10.0.0.1:33&echo"}){bool rejected=false;try{Bridge.Endpoint(s);}catch{rejected=true;}Check(rejected,"reject malformed endpoint");}
        var data=Bridge.Scan(true);
        foreach(var p in data.Devices)Console.WriteLine("device state={0} model={1} USB={2} WLAN={3} emulator={4}",p.Status,p.Info?.Model,p.Wired!=null&&!p.Wired.Emulated,p.Wireless!=null,p.Wired?.Emulated==true);
    }
}
}
