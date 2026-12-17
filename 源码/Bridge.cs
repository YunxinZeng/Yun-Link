using System;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Globalization;

namespace DroidDesk {
internal class Port {
    public string Address, Status, Model, Transport;
    public AdbEpoch Epoch;
    public bool Same(Port p)=>Ready && p?.Ready==true && Key==p.Key && Address==p.Address && Transport==p.Transport && Epoch==p.Epoch && Info.Boot==p.Info.Boot && Info.RawSerial==p.Info.RawSerial;
    public string Pinned=>!string.IsNullOrEmpty(Transport)?"-t "+Transport+" ":Bridge.Target(Address);
    public string Badge=>(Emulated?"模拟器":Wifi?"无线":"USB")+" · "+FileNames.Badge(Key)+" / T"+Transport;
    public bool Wifi, Emulated;
    public Info Info;
    public bool Ready => Status=="device" && Info!=null;
    public string Key => Info==null?"link@"+Address:Info.Anonymous?"link@"+Address+"@"+Transport:Info.Serial;
}
internal class Info {
    public bool Anonymous,Tablet;
    public string Glyph=>Tablet?"\uE70A":"\uE8EA";
    public string RawSerial, Boot, Serial, Name, Maker, Model, Android, Size, Dpi, Ip;
    public int Api, Level=-1, Charge, Temp, WifiStandard, TxMbps, RxMbps, Frequency;
    public string Radio=>WifiStandard==8?"Wi-Fi 7":WifiStandard==7?"802.11ad":WifiStandard>=4&&WifiStandard<=6?"Wi-Fi "+WifiStandard:"WLAN";
    public string Band=>Frequency>=5925?"6 GHz":Frequency>=4900?"5 GHz":Frequency>=2400?"2.4 GHz":"";
    public bool Wireless;
    public double Total, Used;
    public DateTime ReadAt=DateTime.UtcNow;
}
internal class Discovery {
    public string Name, Address;
    public bool Pair;
}
internal class Device {
    public List<Port> Links;
    public string Id;
    public Port Wireless=>Links.FirstOrDefault(x=>x.Wifi && x.Ready);
    public Port Wired=>Links.FirstOrDefault(x=>!x.Wifi && x.Ready);
    public Info Info=> (Wireless??Wired)?.Info;
    public string Label=>Info?.Name??Links[0].Model??Id;
    public string Status=>Links[0].Status;
    public bool Ready=>Info!=null;
    public Port Route(bool preferUsb)=>preferUsb?(Wired??Wireless):(Wireless??Wired);
}
internal class Snapshot {
    public List<Device> Devices=new List<Device>();
    public List<Discovery> Services=new List<Discovery>();
    public string WirelessLink="",WirelessMode="WLAN",WirelessInfo="";
    [DllImport("wlanapi.dll")] static extern uint WlanOpenHandle(uint version,IntPtr reserved,out uint negotiated,out IntPtr handle);
    [DllImport("wlanapi.dll")] static extern uint WlanQueryInterface(IntPtr handle,ref Guid id,uint opcode,IntPtr reserved,out uint size,out IntPtr data,IntPtr kind);
    [DllImport("wlanapi.dll")] static extern void WlanFreeMemory(IntPtr data);
    [DllImport("wlanapi.dll")] static extern uint WlanCloseHandle(IntPtr handle,IntPtr reserved);
    public Snapshot(){
        IntPtr handle=IntPtr.Zero,data=IntPtr.Zero;
        try{
            var wifi=System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().Where(
                n=>n.NetworkInterfaceType==System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211&&
                    n.OperationalStatus==System.Net.NetworkInformation.OperationalStatus.Up).ToArray();
            if(wifi.Length!=1||wifi[0].Speed<=0)return;
            double rate=wifi[0].Speed/1000000.0;
            WirelessLink=rate>=1000?(rate/1000).ToString("0.##")+" Gbps":rate.ToString("0")+" Mbps";
            if(!Guid.TryParse(wifi[0].Id,out var id)||WlanOpenHandle(2,IntPtr.Zero,out _,out handle)!=0)return;
            // WLAN_REALTIME_CONNECTION_QUALITY from the Windows SDK. No WLAN
            // profile name, SSID, BSSID or location information is requested.
            const uint quality=19;
            if(WlanQueryInterface(handle,ref id,quality,IntPtr.Zero,out var size,out data,IntPtr.Zero)!=0||size<24||data==IntPtr.Zero)return;
            var phy=Marshal.ReadInt32(data);
            WirelessMode=phy==11?"Wi-Fi 7":phy==10?"Wi-Fi 6":phy==8?"Wi-Fi 5":phy==7?"Wi-Fi 4":"WLAN";
            int rx=Marshal.ReadInt32(data,8)/1000,tx=Marshal.ReadInt32(data,12)/1000;
            if(rx>0&&tx>0)WirelessInfo="↑ "+tx+"    ↓ "+rx+" Mbps";
            if(size>=36&&Marshal.ReadInt32(data,20)>0){
                int freq=Marshal.ReadInt32(data,28);
                string band=freq>=5925&&freq<7200?"6 GHz":freq>=4900&&freq<5925?"5 GHz":freq>=2400&&freq<2500?"2.4 GHz":"";
                if(Marshal.ReadInt32(data,16)!=0)WirelessMode+="   ·   MLO";
                else if(band.Length>0)WirelessMode+="   ·   "+band;
            }
        }catch(Exception){ /* Older WLAN stacks may only expose the negotiated rate. */ }
        finally{
            if(data!=IntPtr.Zero)WlanFreeMemory(data);
            if(handle!=IntPtr.Zero)WlanCloseHandle(handle,IntPtr.Zero);
        }
    }
}
internal static class Bridge {
    public static readonly string Root=AppDomain.CurrentDomain.BaseDirectory;
    static string Tool(string env,string relative){
        var local=Path.Combine(Root,relative);
        var custom=Environment.GetEnvironmentVariable(env);
#if LOCAL_TEST
        var config=Path.Combine(Root,"tools.local");
        if(File.Exists(config)){
            var lines=File.ReadAllLines(config);
            if(lines.Length==2)custom=lines[env=="ANDROIDDESK_ADB"?0:1];
        }
#endif
        return !File.Exists(local)&&!string.IsNullOrEmpty(custom)&&Path.IsPathRooted(custom)&&File.Exists(custom)?custom:local;
    }
    public static string Adb { get; private set; }=Tool("ANDROIDDESK_ADB",@"adb\adb.exe");
    public static string Scrcpy { get; private set; }=Tool("ANDROIDDESK_SCRCPY",@"Screen control miracast\scrcpy.exe");
    public static readonly string Screen=Path.Combine(Root,"Screen control miracast"), Saved=Path.Combine(Screen,"截图"), Wifi=Path.Combine(Root,"wireless control"), Memory=Path.Combine(Wifi,"devices.tsv");
    static readonly object gate=new object();
    static readonly Dictionary<string,Info> cache=new Dictionary<string,Info>();
    static readonly Dictionary<string,DateTime> attempts=new Dictionary<string,DateTime>();
    static readonly Dictionary<string,string> known=new Dictionary<string,string>();
    static readonly Dictionary<string,string> previousAddress=new Dictionary<string,string>();
    static readonly HashSet<string> paused=new HashSet<string>();
    static readonly Regex safe=new Regex(@"^[0-9A-Za-z._:%\[\]@+\-]{1,220}$");
    public static string Version="";
    static Bridge(){
        if(File.Exists(Memory)) foreach(var row in File.ReadAllLines(Memory)){
            var p=row.Split('\t');if(p.Length<3||!safe.IsMatch(p[0])||!safe.IsMatch(p[1]))continue;
            known[p[0]]=p[1]; if(p[2]=="0") paused.Add(p[0]);
            if(p.Length>=4&&safe.IsMatch(p[3]))previousAddress[p[0]]=p[3];
        }
        ReadVersion();
    }
    public static void ReadVersion(){
        var prop=Path.Combine(Path.GetDirectoryName(Adb),"source.properties");
        try { Version=File.Exists(prop)?Match(File.ReadAllText(prop),@"Pkg.Revision=([\d.]+)"):""; }
        catch(IOException){Version="";}
        catch(UnauthorizedAccessException){Version="";}
    }
    // Explicit selection only. Never search PATH, reuse an older panel or persist a path to an executable.
    public static void UseDeviceTools(string adb){
        var folder=new FileInfo(adb).Directory;
        if(folder?.Parent==null||!String.Equals(Path.GetFileName(adb),"adb.exe",StringComparison.OrdinalIgnoreCase)
           ||!File.Exists(adb)||!File.Exists(Path.Combine(folder.FullName,"AdbWinApi.dll"))
           ||!File.Exists(Path.Combine(folder.FullName,"AdbWinUsbApi.dll")))
            throw new IOException("请选择可信工具目录中完整的 adb\\adb.exe。");
        var mirror=Path.Combine(folder.Parent.FullName,@"Screen control miracast\scrcpy.exe");
        if(!File.Exists(mirror)||!File.Exists(Path.Combine(Path.GetDirectoryName(mirror),"scrcpy-server")))
            throw new IOException("找不到配套投屏工具，请检查与 adb 同级的 Screen control miracast 文件夹。");
        Adb=adb;Scrcpy=mirror;ReadVersion();
    }
    static void Save(){
        Directory.CreateDirectory(Wifi);
        File.WriteAllLines(Memory,known.Select(x=>x.Key+"\t"+x.Value+"\t"+(paused.Contains(x.Key)?"0":"1")+"\t"+(previousAddress.TryGetValue(x.Key,out var ep)?ep:"")).ToArray(),new UTF8Encoding(false));
    }
    static string Match(string s,string regex)=>Regex.Match(s,regex,RegexOptions.Multiline).Groups[1].Value;
    static int Num(string s){int n;return int.TryParse(s,out n)?n:0;}
    static double GiB(string s){long n;return long.TryParse(s,out n)?n/1048576.0:0;}
    internal static string Target(string a){
        if(a==null || !safe.IsMatch(a) || a.StartsWith("-")) throw new Exception("设备标识无效，请重新连接");
        return "-s "+a+" ";
    }
    public static string Endpoint(string value){
        value=value.Trim();
        var m=Regex.Match(value,@"^(\d{1,3}(?:\.\d{1,3}){3}|\[[0-9a-fA-F:%\.]+\]):(\d{1,5})$");
        IPAddress ip;
        if(!m.Success || !IPAddress.TryParse(m.Groups[1].Value,out ip) || Num(m.Groups[2].Value)<1||Num(m.Groups[2].Value)>65535)throw new Exception("请输入设备页面上的 IP 地址和端口，例如 192.168.1.8:37001");
        return value;
    }
    static ProcessStartInfo Config(string file,string args) {
        var psi=new ProcessStartInfo(file,args){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(file)};
        psi.EnvironmentVariables["ADB"]=Adb;
        psi.EnvironmentVariables["PATH"]=Path.GetDirectoryName(Adb)+";"+Path.GetDirectoryName(Scrcpy)+";"+Environment.GetEnvironmentVariable("PATH");
        return psi;
    }
    internal static string Run(string args,int timeout=5500,string input=null,string binary=null) {
        var psi=Config(Adb,args);
        psi.RedirectStandardOutput=psi.RedirectStandardError=true;
        psi.StandardErrorEncoding=Encoding.UTF8;
        if(binary==null)psi.StandardOutputEncoding=Encoding.UTF8;
        psi.RedirectStandardInput=input!=null;
        using(var p=Process.Start(psi)){
            var err=p.StandardError.ReadToEndAsync();
            var text=binary==null?p.StandardOutput.ReadToEndAsync():null;
            using(var output=binary==null?null:File.Create(binary)){
                Task bytes=output==null?null:p.StandardOutput.BaseStream.CopyToAsync(output);
                if(input!=null){p.StandardInput.WriteLine(input);p.StandardInput.Close();}
                if(!p.WaitForExit(timeout)){
                    try{p.Kill();}catch{}
                    throw new Exception("设备响应超时，请确认设备已唤醒且网络畅通");
                }
                if(bytes!=null)bytes.GetAwaiter().GetResult();
                var data=text==null?"":text.Result.Trim();
                if(p.ExitCode!=0)throw new Exception(input!=null?"配对失败，请检查配对码和配对端口":Reason(err.Result+" "+data));
                return data;
            }
        }
    }
    static string Reason(string s) {
        if(s.Contains("unauthorized"))return "请在设备上允许此电脑进行调试";
        if(s.Contains("offline"))return "设备离线，请重新连接";
        if(s.Contains("not found")||s.Contains("closed"))return "设备已断开";
        return "操作失败。"+string.Join(" ",s.Trim().Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)).SubstringSafe(118);
    }
    public static string Short(this string s,int max)=>s!=null&&s.Length>max?s.Substring(0,max)+"…":s;
    static string SubstringSafe(this string s,int n)=>s.Short(n);
    public static List<Port> ParseList(string list) {
        var result=new List<Port>();
        foreach(var row in list.Split('\n')){
            var p=Regex.Split(row.Trim(),@"\s+");
            if(p.Length<2||p[0]=="List"||!safe.IsMatch(p[0])||!Regex.IsMatch(p[1],@"^(device|unauthorized|offline|recovery|bootloader|sideload|authorizing|connecting|rescue)$"))continue;
            var model=Match(row,@"\bmodel:(\S+)").Replace('_',' ');
            bool emu=p[0].StartsWith("emulator-")||p[0].StartsWith("127.0.0.1:")||p[0].StartsWith("localhost:");
            result.Add(new Port{Address=p[0],Transport=Match(row,@"\btransport_id:(\d+)\b"),Status=p[1],Model=model.Length>0?model:null,Emulated=emu,Wifi=!emu&&(Regex.IsMatch(p[0],@":\d+$")||p[0].Contains("._adb-tls-connect."))});
        }
        return result;
    }
    public static List<Discovery> ParseServices(string text){
        var r=new List<Discovery>();
        foreach(var line in text.Split('\n')){
            var m=Regex.Match(line,@"^\s*(\S+)\s+_adb-tls-(connect|pairing)\._tcp\.?\s+(\S+)");
            if(!m.Success||!safe.IsMatch(m.Groups[1].Value))continue;
            try{r.Add(new Discovery{Name=m.Groups[1].Value,Pair=m.Groups[2].Value=="pairing",Address=Endpoint(m.Groups[3].Value)});}catch{}
        }
        return r;
    }
    static List<Discovery> Discover(){try{return ParseServices(Run("mdns services",3500));}catch{return new List<Discovery>();}}
    const string Query=@"shell ""getprop ro.serialno; settings get global device_name; getprop ro.product.manufacturer; getprop ro.product.model; getprop ro.build.version.release; getprop ro.build.version.sdk; wm size; wm density; df -k /data | tail -1; dumpsys battery; ip -o -4 addr show wlan0 2>/dev/null; echo wireless=$(settings get global adb_wifi_enabled); echo boot=$(cat /proc/sys/kernel/random/boot_id 2>/dev/null); echo characteristics=$(getprop ro.build.characteristics); cmd wifi status 2>/dev/null | grep -oiE '(Wi-Fi standard|Tx Link speed|Rx Link speed|Frequency): [0-9a-z.]+'; true""";
    internal static bool IsTablet(string characteristics,string model,int shortSide,int density){
        var values=characteristics.ToLowerInvariant().Split(',');
        if(values.Contains("tablet")||model=="TB324ZC")return true;
        if(values.Contains("phone")||values.Contains("handset"))return false;
        return density>0&&shortSide*160.0/density>=600;
    }
    internal static int Standard(string data){
        string token=Match(data,@"(?i)^Wi-Fi standard: ([0-9a-z.]+)").ToLowerInvariant();
        switch(token.Replace("802.","")){
            case "11be":return 8;case "11ad":return 7;case "11ax":return 6;case "11ac":return 5;case "11n":return 4;
            default:return Num(token);
        }
    }
    static Info Read(Port p){
        var data=Run(p.Pinned+Query,6500);
        var lines=data.Replace("\r","").Split('\n');
        if(lines.Length<6)throw new Exception("设备信息尚未就绪");
        var sn=lines[0].Trim();
        var anon=p.Emulated||!Regex.IsMatch(sn,@"^[A-Za-z0-9_.-]{4,128}$")||Regex.IsMatch(sn,@"^(unknown|null|0123456789abcdef|0+|1234567890|none|default|android|emulator.*)$",RegexOptions.IgnoreCase);
        var name=lines[1].Trim();if(name==""||name=="null")name=lines[3].Trim();
        var df=Regex.Match(data,@"(?m)^\S+\s+(\d+)\s+(\d+)\s+\d+\s+\d+%\s+/data");
        var size=Match(data,@"Override size: (\d+x\d+)");if(size=="")size=Match(data,@"Physical size: (\d+x\d+)");
        var lvl=Match(data,@"^\s*level: (\d+)");int scale=Num(Match(data,@"^\s*scale: (\d+)"));
        var res=size.Split('x');
        var dpi=Match(data,@"Physical density: (\d+)");
        bool tablet=IsTablet(Match(data,@"^characteristics=(.*)"),lines[3].Trim(),res.Length==2?Math.Min(Num(res[0]),Num(res[1])):0,Num(dpi));
        return new Info{Tablet=tablet,RawSerial=sn,Boot=Match(data,@"^boot=([a-fA-F0-9-]+)"),Anonymous=anon,Serial=anon?p.Address:sn,Name=name,Maker=lines[2].Trim(),Model=lines[3].Trim(),Android=lines[4].Trim(),Api=Num(lines[5]),
            Ip=Match(data,@"\binet ([\d.]+)/"),Wireless=data.Contains("wireless=1"),
            WifiStandard=Standard(data),Frequency=Num(Match(data,@"(?i)^Frequency: (\d+)")),
            TxMbps=Num(Match(data,@"(?i)^Tx Link speed: (\d+)")),RxMbps=Num(Match(data,@"(?i)^Rx Link speed: (\d+)")),
            Dpi=dpi,Size=res.Length==2?(tablet?Math.Max(Num(res[0]),Num(res[1]))+" × "+Math.Min(Num(res[0]),Num(res[1])):res[0]+" × "+res[1]):"—",
            Level=lvl==""?-1:Num(lvl)*100/(scale>0?scale:100),Charge=Num(Match(data,@"^\s*status: (\d+)")),
            Temp=Num(Match(data,@"^\s*temperature: (-?\d+)")),
            Total=GiB(df.Groups[1].Value),Used=GiB(df.Groups[2].Value)};
    }
    public static List<Device> Group(List<Port> list){
        return list.GroupBy(p=>p.Key).Select(g=>new Device{Id=g.Key,Links=g.ToList()}).OrderByDescending(x=>x.Ready).ThenBy(x=>x.Label).ToList();
    }
    static bool ServiceLink(Discovery d,Port p)=>d.Address==p.Address||p.Address.StartsWith(d.Name+"._adb-tls-connect.");
    static AdbEpoch epoch;
    static List<Port> Poll(bool fresh) {
        if(epoch==null||!epoch.Alive){
            Run("devices -l",12000);
            epoch=AdbEpoch.Open();
            cache.Clear();
        }
        var ports=ParseList(Run("devices -l",12000));
        foreach(var p in ports)p.Epoch=epoch;
        foreach(var a in cache.Keys.ToList())if(!ports.Any(x=>x.Address+"#"+x.Transport==a&&x.Status=="device"))cache.Remove(a);
        foreach(var p in ports.Where(x=>x.Status=="device")){
            try{
                Info info;var key=p.Address+"#"+p.Transport;
                if(fresh||!cache.TryGetValue(key,out info)||(DateTime.UtcNow-info.ReadAt).TotalSeconds>14)
                    cache[key]=info=Read(p);
                p.Info=info;
            }catch{p.Status="offline";cache.Remove(p.Address+"#"+p.Transport);}
        }
        return ports;
    }
    static void Remember(string key,string service,bool enable,string endpoint,List<Port> ports){
        string old;
        if(previousAddress.TryGetValue(key,out old)&&old!=endpoint){
            // ADB keeps retrying expired wireless ports. Retire only the old, verified
            // offline address after the same physical device has a new working link.
            var stale=ports.FirstOrDefault(p=>p.Address==old&&p.Wifi&&p.Status=="offline");
            if(stale!=null){
                try {
                    var again=ParseList(Run("devices -l"));
                    if(again.Any(p=>p.Address==old&&p.Status=="offline"&&p.Wifi)){
                        Run("disconnect "+Endpoint(old)); ports.Remove(stale);
                    }
                }catch{}
            }
        }
        if(!safe.IsMatch(key)||!safe.IsMatch(service))return;
        var changed=!known.ContainsKey(key)||known[key]!=service||old!=endpoint;
        previousAddress[key]=endpoint;
        if(enable)changed|=paused.Remove(key);
        known[key]=service;
        if(changed)Save();
    }
    public static Snapshot Scan(bool force=false) {
        lock(gate) {
            var ports=Poll(force);
            var services=Discover();
            foreach(var d in services.Where(x=>!x.Pair)){
                var live=ports.FirstOrDefault(p=>p.Ready&&p.Wifi&&ServiceLink(d,p));
                if(live!=null){if(!live.Info.Anonymous)Remember(live.Key,d.Name,false,d.Address,ports);continue;}
                // Never dial unrelated LAN devices. Match a remembered service or an authorized USB identity and its WLAN address.
                var usb=ports.FirstOrDefault(p=>p.Ready&&!p.Info.Anonymous&&!p.Wifi&&p.Info.Ip.Length>0&&d.Address.StartsWith(p.Info.Ip+":")&&d.Name.StartsWith("adb-"+p.Key+"-"));
                var id=usb?.Key??known.FirstOrDefault(k=>k.Value==d.Name).Key;
                if(id==null||paused.Contains(id)||ports.Any(p=>p.Wifi&&p.Ready&&p.Key==id))continue;
                DateTime last;
                if(!force && attempts.TryGetValue(d.Name,out last)&&(DateTime.UtcNow-last).TotalSeconds<20)continue;
                attempts[d.Name]=DateTime.UtcNow;
                try{
                    var msg=Run("connect "+d.Address,4800);
                    if(!msg.Contains("connected to"))continue;
                    ports=Poll(true);
                    var online=ports.FirstOrDefault(p=>p.Ready&&p.Wifi&&ServiceLink(d,p));
                    if(online!=null && online.Key==id)Remember(id,d.Name,true,d.Address,ports);
                    else if(online!=null){Run("disconnect "+d.Address);ports=Poll(false);}
                }catch{}
            }
            return new Snapshot{Devices=Group(ports),Services=services};
        }
    }
    public static string Connect(string addr,string pass=null){
        lock(gate) {
            addr=Endpoint(addr);
            string guid="";
            if(pass!=null){
                var message=Run("pair "+addr,16000,pass);
                if(!message.Contains("Successfully paired"))throw new Exception("配对失败，请检查配对码和配对端口");
                guid=Match(message,@"guid=([A-Za-z0-9_.-]+)");
                string host=addr.Substring(0,addr.LastIndexOf(':')+1);
                for(int i=0;i<10;i++){
                    Thread.Sleep(480);
                    var candidates=Discover().Where(x=>!x.Pair&&x.Address.StartsWith(host)).ToList();
                    var svc=candidates.FirstOrDefault(x=>x.Name==guid)??(candidates.Count==1?candidates[0]:null);
                    if(svc!=null){addr=svc.Address;break;}
                    if(i==9)return "配对成功。等待设备广播，或用无线调试主页的连接端口直接连接";
                }
            }
            var s=Run("connect "+addr,10000);
            if(!s.Contains("connected to"))throw new Exception((pass==null?"":"已配对。")+"连接失败，请使用无线调试主页上的连接端口");
            Thread.Sleep(450);
            var d=Discover().FirstOrDefault(x=>x.Address==addr&&!x.Pair);
            var routes=Poll(true);
            var port=routes.FirstOrDefault(p=>p.Ready&&p.Wifi&&(p.Address==addr||(d!=null&&ServiceLink(d,p))));
            if(port==null)throw new Exception("请在设备上完成授权，然后刷新连接");
            if(d!=null&&!port.Info.Anonymous)Remember(port.Key,d.Name,true,d.Address,routes);
            else if(paused.Remove(port.Key))Save();
            return (pass==null?"已无线连接  ":"已配对并连接  ")+port.Info.Name;
        }
    }
    public static string Enable(Device d){
        lock(gate){
            if(d.Wired==null||d.Wired.Emulated)throw new Exception("请先通过 USB 授权，或选择无线配对");
            if(d.Wired.Info.Api<30)throw new Exception(" Android 11 以下请使用 USB");
            if(paused.Remove(d.Id))Save();
            var a=d.Wired.Pinned;
            Run(a+"shell settings put global adb_wifi_enabled 1");
            return "请在设备上确认无线调试授权。连接成功后可以拔线";
        }
    }
    public static string Disconnect(Device d){
        lock(gate){
            paused.Add(d.Id);Save();
            foreach(var p in d.Links.Where(x=>x.Wifi))Run("disconnect "+p.Address);
            return "已断开这台设备的无线连接，保留配对";
        }
    }
    public static string Capture(Port p){
        Directory.CreateDirectory(Saved);
        var path=Path.Combine(Saved,"Android-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+".png");
        try{
            Run(p.Pinned+"exec-out screencap -p",17000,null,path);
            using(var f=File.OpenRead(path)){var b=new byte[8];if(f.Read(b,0,8)!=8||BitConverter.ToString(b)!="89-50-4E-47-0D-0A-1A-0A")throw new Exception("设备没有返回有效的截图");}
            return "截图已保存到投屏目录的「截图」文件夹";
        }catch{if(File.Exists(path))File.Delete(path);throw;}
    }
    public static Process Mirror(Port p,int quality,bool sound,bool input,bool otg){
        if(otg&&(p.Wifi||p.Emulated))throw new Exception("OTG 直通需要 USB 连接");
        var args=Target(p.Address);
        if(otg)args+="--otg --gamepad=aoa";
        else args+=new[]{"--max-size=1600 --video-bit-rate=10M","--max-size=0 --video-bit-rate=20M","--max-size=1024 --video-bit-rate=5M"}[quality]+
            " --max-fps=60 --no-clipboard-autosync"+(sound?"":" --no-audio")+(input?" --keyboard=uhid --mouse=uhid --gamepad=uhid":"");
        var psi=Config(Scrcpy,args+" --window-title=\"Android • "+(otg?"OTG":p.Wifi?"Wi-Fi":"USB")+" • "+p.Address+"\"");
        return Process.Start(psi);
    }
    public static void Terminal(Port p){
        Target(p.Address);
        var psi=Config(Environment.GetEnvironmentVariable("ComSpec"),"/d /k adb devices -l");
        psi.WorkingDirectory=Path.GetDirectoryName(Adb);
        psi.EnvironmentVariables["ANDROID_SERIAL"]=p.Address;
        psi.CreateNoWindow=false;
        Process.Start(psi);
    }
}
}
