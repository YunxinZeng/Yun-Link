using System;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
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
    public string RawSerial, Boot, Serial, Name, Maker, Model, Android, Size, Dpi, Ip, Avd;
    public int Api, Level=-1, Charge, Temp, WifiStandard, TxMbps, RxMbps, Frequency;
    public string Radio=>WifiStandard==8?"Wi-Fi 7":WifiStandard==7?"802.11ad":WifiStandard>=4&&WifiStandard<=6?"Wi-Fi "+WifiStandard:"WLAN";
    public string Band=>Frequency>=5925?"6 GHz":Frequency>=4900?"5 GHz":Frequency>=2400?"2.4 GHz":"";
    public bool Wireless,DebugStateKnown;
    public int TlsPort;
    public bool? SameLan;
    public double Total, Used;
    public DateTime ReadAt=DateTime.UtcNow;
}
internal class Discovery {
    public string Name, Address;
    public bool Pair;
}
internal sealed class PairedOffline : Exception {
    public readonly string Guid;
    public PairedOffline(string guid=""):base("已配对，尚未连接。请确认两端在同一网络、无线调试已开启。等待自动连接或输入主页上的新地址和连接端口。"){Guid=guid;}
    public bool Service(string name)=>Guid.Length>0&&(name==Guid||Regex.IsMatch(name,@"\A"+Regex.Escape(Guid)+@" \([0-9]{1,5}\)\z"));
    public bool Matches(Port p){
        if(p?.Ready!=true||p.Info.Anonymous||String.IsNullOrEmpty(p.Key))return false;
        int last=Guid.LastIndexOf('-');
        return last>4&&last<Guid.Length-1&&Guid.Substring(0,last)=="adb-"+p.Key;
    }
    public Port Online(IEnumerable<Port> ports)=>ports.FirstOrDefault(p=>p.Wifi&&Matches(p));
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
    // DNS-SD adds e.g. " (2)" on name conflicts. Never allow arbitrary spaces
    // in CLI targets and never drop the suffix from the actual transport name.
    const string Numbered=@"adb-[A-Za-z0-9_.-]{1,160} \([0-9]{1,5}\)";
    static bool ServiceName(string s)=>safe.IsMatch(s)||Regex.IsMatch(s,@"\A"+Numbered+@"\z");
    static bool ValidTarget(string s)=>!String.IsNullOrEmpty(s)&&!s.StartsWith("-")&&
        (safe.IsMatch(s)||Regex.IsMatch(s,@"\A"+Numbered+@"\._adb-tls-connect\._tcp\.?\z"));
    static string Argument(string s){
        if(!ValidTarget(s))throw new Exception("设备标识无效，请重新连接");
        return s.Contains(" ")?"\""+s+"\"":s;
    }
    public static string Version="";
    static Bridge(){
        if(File.Exists(Memory)) foreach(var row in File.ReadAllLines(Memory)){
            var p=row.Split('\t');if(p.Length<3||!safe.IsMatch(p[0])||!ServiceName(p[1]))continue;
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
        return "-s "+Argument(a)+" ";
    }
    public static string Endpoint(string value){
        value=Regex.Replace(value.Trim().Replace('：',':'),@"\s*:\s*(?=[0-9]{1,5}$)",":");
        var m=Regex.Match(value,@"^(\d{1,3}(?:\.\d{1,3}){3}|\[[0-9a-fA-F:%\.]+\]):(\d{1,5})$");
        IPAddress ip;
        if(!m.Success || !IPAddress.TryParse(m.Groups[1].Value,out ip) || Num(m.Groups[2].Value)<1||Num(m.Groups[2].Value)>65535)throw new Exception("请输入设备页面上的 IP 地址和端口，例如 192.168.1.8:37001");
        return value;
    }
    internal static ProcessStartInfo Config(string file,string args) {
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
            var entry=Regex.Match(row.Trim(),@"^(\S+(?: \([0-9]{1,5}\)\._adb-tls-connect\._tcp\.?)?)\s+(device|unauthorized|offline|recovery|bootloader|sideload|authorizing|connecting|rescue)(?:\s|$)");
            if(!entry.Success)continue;
            var address=entry.Groups[1].Value;
            if(address=="List"||!ValidTarget(address))continue;
            var model=Match(row,@"\bmodel:(\S+)").Replace('_',' ');
            bool emu=address.StartsWith("emulator-")||address.StartsWith("127.0.0.1:")||address.StartsWith("localhost:");
            result.Add(new Port{Address=address,Transport=Match(row,@"\btransport_id:(\d+)\b"),Status=entry.Groups[2].Value,Model=model.Length>0?model:null,Emulated=emu,Wifi=!emu&&(Regex.IsMatch(address,@":\d+$")||address.Contains("._adb-tls-connect."))});
        }
        return result;
    }
    public static List<Discovery> ParseServices(string text){
        var r=new List<Discovery>();
        foreach(var line in text.Split('\n')){
            var m=Regex.Match(line,@"^\s*(\S+(?: \([0-9]{1,5}\))?)\s+_adb-tls-(connect|pairing)\._tcp\.?\s+(\S+)");
            if(!m.Success||!ServiceName(m.Groups[1].Value))continue;
            try{r.Add(new Discovery{Name=m.Groups[1].Value,Pair=m.Groups[2].Value=="pairing",Address=Endpoint(m.Groups[3].Value)});}catch{}
        }
        return r;
    }
    static List<Discovery> Discover(){try{return ParseServices(Run("mdns services",3500));}catch{return new List<Discovery>();}}
    const string Query=@"shell ""getprop ro.serialno; settings get global device_name; getprop ro.product.manufacturer; getprop ro.product.model; getprop ro.build.version.release; getprop ro.build.version.sdk; wm size; wm density; df -k /data | tail -1; dumpsys battery; ip -o -4 addr show wlan0 2>/dev/null; echo wireless=$(settings get global adb_wifi_enabled); echo tlsport=$(getprop service.adb.tls.port 2>/dev/null); echo boot=$(cat /proc/sys/kernel/random/boot_id 2>/dev/null); echo avd=$(getprop ro.boot.qemu.avd_name); echo characteristics=$(getprop ro.build.characteristics); cmd wifi status 2>/dev/null | grep -oiE '(Wi-Fi standard|Tx Link speed|Rx Link speed|Frequency): [0-9a-z.]+'; true""";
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
    internal static bool InSubnet(IPAddress remote,IPAddress local,IPAddress mask){
        var a=remote.GetAddressBytes();var b=local.GetAddressBytes();var m=mask.GetAddressBytes();
        if(a.Length!=4||b.Length!=4||m.Length!=4||m[0]==0||remote.Equals(local)||IPAddress.IsLoopback(remote)||a[0]>=224)return false;
        for(int i=0;i<4;i++)if((a[i]&m[i])!=(b[i]&m[i]))return false;
        return true;
    }
    static bool? OnLocalLan(string ip){
        if(!IPAddress.TryParse(ip,out var remote))return null;
        try{
            var addresses=NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up&&
                (n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211||n.NetworkInterfaceType==NetworkInterfaceType.Ethernet))
                .SelectMany(n=>n.GetIPProperties().UnicastAddresses).Where(u=>u.Address.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork&&u.IPv4Mask!=null).ToList();
            if(addresses.Count>0)return addresses.Any(u=>InSubnet(remote,u.Address,u.IPv4Mask));
        }catch(NetworkInformationException){}
        return null;
    }
    internal static string UsbHint(Info h){
        if(h==null||h.Api<30)return "";
        if(String.IsNullOrEmpty(h.Ip))return "未读到手机 Wi-Fi 地址，请确认已连接电脑所在的网络。";
        if(h.SameLan==false)return "手机和电脑不在同一网段，请检查 Wi-Fi。"+(h.DebugStateKnown&&!h.Wireless?"手机无线调试已关闭。":"");
        if(h.DebugStateKnown&&!h.Wireless)return "手机无线调试已关闭。请在开发者选项中开启，已有配对可继续使用。";
        return "等待无线连接。若已配对，请核对手机无线调试主页当前的连接端口。";
    }
    internal static string UsbEndpoint(Port usb){
        if(usb?.Ready!=true||usb.Wifi||usb.Emulated||usb.Info.Anonymous||usb.Info.Api<30||
            !usb.Info.Wireless||usb.Info.SameLan!=true||usb.Info.TlsPort<1||usb.Info.TlsPort>65535)return null;
        return Endpoint(usb.Info.Ip+":"+usb.Info.TlsPort);
    }
    internal const string ClientPackage="dev.androiddesk.client.parity";
    const string DockPreview=ClientPackage+".dock";
    const string DeskHome="/com.limelight.DeskHome";
    internal enum DockEntry { Desktop, Market, Files, Local, External }
    internal static string DockAction(DockEntry entry){
        switch(entry){
            case DockEntry.Desktop:return "dev.androiddesk.action.DOCK";
            case DockEntry.Local:return "dev.androiddesk.action.DOCK_LOCAL";
            case DockEntry.External:return "dev.androiddesk.action.DOCK_EXTERNAL";
            case DockEntry.Market:return "dev.androiddesk.action.DOCK_MARKET";
            case DockEntry.Files:return "dev.androiddesk.action.DOCK_FILES";
            default:throw new ArgumentOutOfRangeException(nameof(entry));
        }
    }
    // pm uses a substring filter. Never launch its result verbatim or select a .test APK.
    internal static string DockClient(string packages,DockEntry entry=DockEntry.Desktop){
        return DockClientAtLeast(packages,entry==DockEntry.Local||entry==DockEntry.External?121531050:entry==DockEntry.Desktop?121531047:121531048);
    }
    internal static string DockClientAtLeast(string packages,long minimum){
        foreach(var id in new[]{ClientPackage,DockPreview}){
            var prefix="package:"+id+" versionCode:";
            var lines=packages.Split('\n').Select(line=>line.Trim()).Where(line=>
                line.StartsWith(prefix,StringComparison.Ordinal)).ToArray();
            if(lines.Length==1&&long.TryParse(lines[0].Substring(prefix.Length),
                NumberStyles.None,CultureInfo.InvariantCulture,out var version)&&version>=minimum)return id;
        }
        return null;
    }
    // Read display tops plus this app family's history. A guest in the background must
    // also be protected: reopening the singleTask desktop can clear its activity stack.
    internal const string DockSnapshot="am get-current-user; dumpsys activity activities | "+
        "grep -E '^ACTIVITY MANAGER ACTIVITIES|^Display #|^[ ]+(topResumedActivity=|mResumedActivity[:=])|^[ ]+[*] Hist .*dev[.]androiddesk[.]client[.]parity'";
    internal enum DockState { Unknown, Idle, Home, Desktop, Market, Files, Guest }
    internal static bool DockReached(DockEntry entry,DockState state)=>
        (entry==DockEntry.Desktop||entry==DockEntry.Local||entry==DockEntry.External)&&state==DockState.Desktop||
        entry==DockEntry.Market&&state==DockState.Market||
        entry==DockEntry.Files&&state==DockState.Files;
    internal static DockState InspectDock(string snapshot,string id,string user){
        var lines=snapshot.Trim().Replace("\r","").Split('\n');
        if(lines.Length<3||lines[0]!=user||!lines[1].StartsWith("ACTIVITY MANAGER ACTIVITIES",StringComparison.Ordinal))
            return DockState.Unknown;
        var app=" u"+Regex.Escape(user)+" "+Regex.Escape(id)+@"/com\.limelight\.";
        bool internalDisplay=false,readTop=false;
        int seen=0;
        var state=DockState.Idle;
        foreach(var line in lines){
            if(line.StartsWith("Display #",StringComparison.Ordinal)){
                internalDisplay=line.StartsWith("Display #0 ",StringComparison.Ordinal);
                if(internalDisplay)seen++;
                continue;
            }
            if(Regex.IsMatch(line,app+@"Dock(?:Linux|Guest) t[0-9]+"))return DockState.Guest;
            if(!internalDisplay||readTop||!Regex.IsMatch(line,@"^\s*(?:topResumedActivity=|mResumedActivity[:=])"))continue;
            readTop=true;
            if(Regex.IsMatch(line,app+@"DockDesktop t[0-9]+"))state=DockState.Desktop;
            else if(Regex.IsMatch(line,app+@"DockMarket t[0-9]+"))state=DockState.Market;
            else if(Regex.IsMatch(line,app+@"DockFiles t[0-9]+"))state=DockState.Files;
            else if(Regex.IsMatch(line,app+@"DeskHome t[0-9]+"))state=DockState.Home;
        }
        return seen==1?state:DockState.Unknown;
    }
    internal static string OpenDock(Port port,DockEntry entry=DockEntry.Desktop){
        var action=DockAction(entry);
        var name=entry==DockEntry.Local?"平板本机桌面":entry==DockEntry.External?"外接桌面":entry==DockEntry.Market?"底座应用市场":entry==DockEntry.Files?"底座文件管理器":"底座桌面";
        // Bind every step to the same authenticated ADB transport. No user-provided intent data.
        string Query(string command,int timeout=6500){
            if(port?.Ready!=true||port.Epoch?.Alive!=true||string.IsNullOrEmpty(port.Transport))throw new Disconnected();
            var reply=Run(port.Pinned+"shell "+command,timeout);
            if(!port.Epoch.Alive)throw new Disconnected();
            return reply;
        }
        var user=Query("am get-current-user").Trim();
        if(!Regex.IsMatch(user,@"\A(?:0|[1-9][0-9]{0,5})\z"))throw new InvalidOperationException("无法确认当前安卓用户，请在设备上打开底座桌面。");
        var id=DockClient(Query("pm list packages --user "+user+" --show-versioncode -e "+ClientPackage),entry);
        if(id==null&&(entry==DockEntry.Local||entry==DockEntry.External))throw new InvalidOperationException("请选择已安装 Yun Link 1.4.0 或更新版本的设备。");
        if(id==null)throw new InvalidOperationException(entry==DockEntry.Desktop?
            "请在所选设备安装或启用Yun Link 1.4.0 或更新版本。":
            "打开"+name+"需要在所选设备安装并启用 Yun Link 1.4.0 或更新版本。");
        var target=id+DeskHome;
        var intent="-a "+action+" -n "+target;
        var resolved=Query("cmd package resolve-activity --brief --user "+user+" "+intent);
        if(!resolved.Split('\n').Any(line=>line.Trim()==target))
            throw new InvalidOperationException("没有找到底座桌面入口，请检查所选设备的 Yun Link 安装。");
        DockState ReadState(){
            using(var wire=new AdbWire(port,CancellationToken.None,3000))
                return InspectDock(wire.Shell(DockSnapshot),id,user);
        }
        var before=ReadState();
        if(before==DockState.Unknown)throw new InvalidOperationException("无法确认安卓用户或底座状态，请在设备上打开。");
        if(before==DockState.Guest)throw new InvalidOperationException("已保留 Linux 或虚拟机会话，请先在安卓端保存并退出。");
        var result=Query("am start -W --user "+user+" --display 0 --activity-single-top "+intent,18000);
        if(!result.Split('\n').Any(line=>line.Trim()=="Status: ok"))
            throw new InvalidOperationException("无法打开"+name+"，请解锁设备并从安卓端重试。");
        var prefix="已请求在 "+port.Info.Name+" 打开"+name+"。";
        try{
            for(int i=0;i<8;i++){
                Thread.Sleep(200);
                var state=ReadState();
                if(DockReached(entry,state))return prefix+"内屏已打开"+name+"，外屏状态请在设备上确认。";
                if(state==DockState.Guest)break;
            }
        }catch(Exception ex)when(ex is IOException||ex is System.Net.Sockets.SocketException||ex is UnauthorizedAccessException){
            return prefix+"未能回读桌面状态，请在安卓端确认。";
        }
        return prefix+"尚未确认目标页面，请在安卓端检查外屏选择。";
    }
    static Info Read(Port p){
        var data=Run(p.Pinned+Query,6500);
        var lines=data.Replace("\r","").Split('\n');
        if(lines.Length<6)throw new Exception("设备信息尚未就绪");
        var sn=lines[0].Trim();
        var anon=p.Emulated||!Regex.IsMatch(sn,@"^[A-Za-z0-9_.-]{4,128}$")||Regex.IsMatch(sn,@"^(unknown|null|0123456789abcdef|0+|1234567890|none|default|android|emulator.*)$",RegexOptions.IgnoreCase);
        var name=lines[1].Trim();if(name==""||name=="null")name=lines[3].Trim();
        string avd=null;
        if(p.Emulated){
            avd=Match(data,@"^avd=([A-Za-z0-9_.-]{1,64})\r?$");if(avd.Length>0)name=avd;
        }
        var df=Regex.Match(data,@"(?m)^\S+\s+(\d+)\s+(\d+)\s+\d+\s+\d+%\s+/data");
        var size=Match(data,@"Override size: (\d+x\d+)");if(size=="")size=Match(data,@"Physical size: (\d+x\d+)");
        var lvl=Match(data,@"^\s*level: (\d+)");int scale=Num(Match(data,@"^\s*scale: (\d+)"));
        var res=size.Split('x');
        var dpi=Match(data,@"Physical density: (\d+)");
        bool tablet=IsTablet(Match(data,@"^characteristics=(.*)"),lines[3].Trim(),res.Length==2?Math.Min(Num(res[0]),Num(res[1])):0,Num(dpi));
        var ip=Match(data,@"\binet ([\d.]+)/");
        var wireless=Match(data,@"^wireless=([01])\r?$");
        return new Info{Tablet=tablet,RawSerial=sn,Avd=avd,Boot=Match(data,@"^boot=([a-fA-F0-9-]+)"),Anonymous=anon,Serial=anon?p.Address:sn,Name=name,Maker=lines[2].Trim(),Model=lines[3].Trim(),Android=lines[4].Trim(),Api=Num(lines[5]),
            Ip=ip,Wireless=wireless=="1",DebugStateKnown=wireless.Length>0,TlsPort=Num(Match(data,@"^tlsport=([0-9]{1,5})\r?$")),
            SameLan=p.Wifi||p.Emulated?null:OnLocalLan(ip),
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
    // adb devices can still expose an authenticated TLS transport after mDNS
    // expires. Retain that service identity, never invent its current port.
    internal static string TransportService(Port p){
        if(!p.Ready||!p.Wifi||p.Info.Anonymous||p.Emulated)return null;
        const string suffix="._adb-tls-connect._tcp";
        var address=p.Address.TrimEnd('.');
        if(!address.EndsWith(suffix,StringComparison.Ordinal))return null;
        var name=address.Substring(0,address.Length-suffix.Length);
        return ServiceName(name)&&name.StartsWith("adb-"+p.Key+"-",StringComparison.Ordinal)?name:null;
    }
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
                if(fresh||!cache.TryGetValue(key,out info)||(DateTime.UtcNow-info.ReadAt).TotalSeconds>(p.Wifi||p.Emulated?14:4))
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
        if(!safe.IsMatch(key)||!ServiceName(service))return;
        var changed=!known.ContainsKey(key)||known[key]!=service||old!=endpoint;
        previousAddress[key]=endpoint;
        if(enable)changed|=paused.Remove(key);
        known[key]=service;
        if(changed)Save();
    }
    static bool Connected(string message)=>message.StartsWith("connected to ",StringComparison.OrdinalIgnoreCase)||
        message.StartsWith("already connected to ",StringComparison.OrdinalIgnoreCase);
    internal static string ConnectError(string message){
        if(message.Contains("10061")||message.IndexOf("refused",StringComparison.OrdinalIgnoreCase)>=0)
            return "手机拒绝了连接。请确认无线调试已开启，换网或重新开启后请使用主页的新连接端口。";
        if(message.Contains("10060")||message.IndexOf("timed out",StringComparison.OrdinalIgnoreCase)>=0||message.Contains("超时"))
            return "连接超时。请确认两端在同一网络、手机无线调试仍开启，并核对主页地址。";
        if(message.IndexOf("authenticate",StringComparison.OrdinalIgnoreCase)>=0)
            return "手机未通过调试认证。请在无线调试的已配对设备中核对这台电脑。";
        return "连接失败，请使用无线调试主页上的连接端口。";
    }
    public static Snapshot Scan(bool force=false,PairedOffline waiting=null) {
        lock(gate) {
            var ports=Poll(force);
            var services=Discover();
            foreach(var port in ports){
                var name=TransportService(port);
                if(name==null||known.ContainsKey(port.Key)||services.Any(s=>!s.Pair&&ServiceLink(s,port)))continue;
                known[port.Key]=name;
                Save();
            }
            foreach(var d in services.Where(x=>!x.Pair)){
                var live=ports.FirstOrDefault(p=>p.Ready&&p.Wifi&&ServiceLink(d,p));
                if(live!=null){if(!live.Info.Anonymous)Remember(live.Key,d.Name,waiting?.Matches(live)==true,d.Address,ports);continue;}
                // Never dial unrelated LAN devices. Match a remembered service or an authorized USB identity and its WLAN address.
                var usb=ports.FirstOrDefault(p=>p.Ready&&!p.Info.Anonymous&&!p.Wifi&&p.Info.Ip.Length>0&&d.Address.StartsWith(p.Info.Ip+":")&&d.Name.StartsWith("adb-"+p.Key+"-"));
                var id=usb?.Key??known.FirstOrDefault(k=>k.Value==d.Name).Key;
                var justPaired=waiting?.Service(d.Name)==true;
                if(id==null&&!justPaired)continue;
                TryWireless(ref ports,d,id,force,justPaired?waiting:null);
            }
            // Some Android builds publish the current TLS port only over an
            // authorized USB session. Never dial a saved IP or a guessed port.
            foreach(var usb in ports.Where(p=>p.Ready&&!p.Wifi&&!p.Emulated).ToArray()){
                var endpoint=UsbEndpoint(usb);
                if(endpoint==null||services.Any(s=>!s.Pair&&s.Address==endpoint))continue;
                var paired=waiting?.Matches(usb)==true;
                if(!known.TryGetValue(usb.Key,out var service)&&!paired)continue;
                TryWireless(ref ports,new Discovery{Name=paired?waiting.Guid:service,Address=endpoint},usb.Key,force,paired?waiting:null);
            }
            return new Snapshot{Devices=Group(ports),Services=services};
        }
    }
    static void TryWireless(ref List<Port> ports,Discovery d,string id,bool force,PairedOffline waiting){
        if(waiting==null&&paused.Contains(id))return;
        if(ports.Any(p=>p.Wifi&&p.Ready&&(p.Key==id||waiting?.Matches(p)==true)))return;
        if(!force&&attempts.TryGetValue(d.Name,out var last)&&(DateTime.UtcNow-last).TotalSeconds<20)return;
        attempts[d.Name]=DateTime.UtcNow;
        try{
            var msg=Run("connect "+Endpoint(d.Address),4800);
            if(!Connected(msg))return;
            ports=Poll(true);
            var online=ports.FirstOrDefault(p=>p.Ready&&p.Wifi&&ServiceLink(d,p));
            if(online==null)return;
            if((id==null||online.Key==id)&&(waiting==null||waiting.Matches(online)))
                Remember(online.Key,d.Name,true,d.Address,ports);
            else if(!msg.StartsWith("already ",StringComparison.OrdinalIgnoreCase)){
                Run("disconnect "+d.Address);ports=Poll(false);
            }
        }catch{ /* Retain USB and retry only on the next discovery cycle. */ }
    }
    internal static Discovery PairedService(IEnumerable<Discovery> services,string host,string guid){
        var same=services.Where(x=>!x.Pair&&x.Address.StartsWith(host,StringComparison.Ordinal)).ToList();
        if(guid.Length==0)return same.Count==1?same[0]:null;
        var exact=same.FirstOrDefault(x=>x.Name==guid);
        if(exact!=null)return exact;
        var numbered=same.Where(x=>Regex.IsMatch(x.Name,@"\A"+Regex.Escape(guid)+@" \([0-9]{1,5}\)\z")).ToList();
        return numbered.Count==1?numbered[0]:null;
    }
    public static Port Connect(string addr,string pass=null,PairedOffline waiting=null){
        lock(gate) {
            addr=Endpoint(addr);
            Discovery paired=null;
            if(pass!=null){
                var message=Run("pair "+addr,16000,pass);
                if(!message.Contains("Successfully paired"))throw new Exception("配对失败，请检查配对码和配对端口");
                var guid=Match(message,@"guid=([A-Za-z0-9_.-]+)");
                waiting=new PairedOffline(guid);
                string host=addr.Substring(0,addr.LastIndexOf(':')+1);
                for(int i=0;i<10;i++){
                    Thread.Sleep(480);
                    if(i==0||i==9){
                        var online=waiting.Online(Poll(false));
                        if(online!=null){if(paused.Remove(online.Key))Save();return online;}
                    }
                    paired=PairedService(Discover(),host,guid);
                    if(paired==null&&i==2){
                        var native=AdbDiscovery.Resolve(guid,false);
                        if(native!=null)paired=PairedService(new[]{native},host,guid);
                    }
                    if(paired!=null){addr=paired.Address;break;}
                    if(i==9)throw waiting;
                }
            }
            string s;
            try{s=Run("connect "+addr,10000);}
            catch(Exception ex){
                if(paired!=null)throw waiting;
                throw new Exception(ConnectError(ex.Message));
            }
            if(!Connected(s)){
                if(paired!=null)throw waiting;
                throw new Exception(ConnectError(s));
            }
            Thread.Sleep(450);
            var d=paired??Discover().FirstOrDefault(x=>x.Address==addr&&!x.Pair);
            var routes=Poll(true);
            var port=routes.FirstOrDefault(p=>p.Ready&&p.Wifi&&(p.Address==addr||(d!=null&&ServiceLink(d,p))));
            if(port==null&&paired!=null)throw waiting;
            if(port==null)throw new Exception("请在设备上完成授权，然后刷新连接");
            if(waiting!=null&&waiting.Guid.StartsWith("adb-")&&!waiting.Matches(port))
                throw new Exception("这个地址对应另一台设备。请核对刚配对手机的无线调试主页。");
            if(d!=null&&!port.Info.Anonymous)Remember(port.Key,d.Name,true,d.Address,routes);
            else if(paused.Remove(port.Key))Save();
            return port;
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
            foreach(var p in d.Links.Where(x=>x.Wifi))Run("disconnect "+Argument(p.Address));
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
    public static Process Mirror(Port p,int quality,bool sound,bool input,bool otg,bool neural=false,bool basicKeys=false,string frameFile=null){
        if(otg&&(p.Wifi||p.Emulated))throw new Exception("OTG 直通需要 USB 连接");
        var args=Target(p.Address);
        if(otg)args+="--otg --gamepad=aoa";
        else args+=new[]{"--max-size=1600 --video-bit-rate=10M","--max-size=0 --video-bit-rate=20M","--max-size=1024 --video-bit-rate=5M"}[quality]+
            " --max-fps=60 --no-clipboard-autosync"+(sound?"":" --no-audio")+
            (input?" --keyboard=uhid --mouse=uhid --gamepad=uhid":" --keyboard=sdk --prefer-text");
        var title=ProductInfo.Name+" · "+(otg?"OTG":p.Emulated?"Android":p.Wifi?"Wi-Fi":"USB")+" · "+FileNames.Badge(p.Key);
        var psi=Config(Scrcpy,args+" --window-title=\""+title+"\"");
        if(!otg)ImeRelay.Configure(psi,!input&&!basicKeys,neural,frameFile);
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
