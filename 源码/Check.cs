using System;
using System.Linq;
using System.Diagnostics;
using System.Threading;
namespace DroidDesk {
class Checks {
    static void Check(bool ok,string title){if(!ok)throw new Exception(title);Console.WriteLine("PASS "+title);}
    public static void Main(string[] args) {
        var ports=Bridge.ParseList("List of devices attached\nusbA device model:Tablet\n192.168.10.2:30001 device model:Tablet\nusbB unauthorized\nemulator-5554 device model:Pixel\nusbC offline\n");
        for(int i=0;i<2;i++)ports[i].Info=new Info{Serial="usbA"};
        var list=Bridge.Group(ports);
        Check(list.Count==4 && list.First().Links.Count==2 && list.First().Route(false).Wifi&&!list.First().Route(true).Wifi,"merge wifi/usb, prefer wireless, keep unrelated devices");
        Check(ports[2].Status=="unauthorized" && ports[3].Emulated && !ports[4].Ready,"USB auth, emulator and offline states");
        var d=Bridge.ParseServices("studio-xyz\t_adb-tls-pairing._tcp\t192.168.1.66:40001\nadb-X-id _adb-tls-connect._tcp. 192.168.1.66:40002\nbad _adb-tls-connect._tcp not:an:address\n");
        Check(d.Count==2&&d[0].Pair&&!d[1].Pair,"separate pairing and connection ports");
        foreach(var s in new[]{"abc:123","127.0.0.1:0","192.168.0.1:65536","10.0.0.1:33&echo"}){bool rejected=false;try{Bridge.Endpoint(s);}catch{rejected=true;}Check(rejected,"reject malformed endpoint");}
        var data=Bridge.Scan(true);
        foreach(var p in data.Devices)Console.WriteLine("{0} {1} {2} USB={3}, WLAN={4}, charge={5}, storage={6}, size={7}",p.Id,p.Status,p.Label,p.Wired?.Address,p.Wireless?.Address,p.Info?.Level,p.Info?.Total,p.Info?.Size);
    }
}
}
