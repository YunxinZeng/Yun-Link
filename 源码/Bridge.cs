using System;
using System.IO;
using System.Net;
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
    public string Address, Status, Model;
    public bool Wifi, Emulated;
    public Info Info;
    public bool Ready => Status=="device" && Info!=null;
    public string Key => Info?.Serial ?? Address;
}
internal class Info {
    public string Serial, Name, Maker, Model, Android, Size, Dpi, Ip;
    public int Api, Level=-1, Charge, Temp;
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

}
internal static class Bridge {
    public static readonly string Root=AppDomain.CurrentDomain.BaseDirectory;
    public static readonly string Adb=Path.Combine(Root,@"adb\adb.exe"), Screen=Path.Combine(Root,"Screen control miracast"), Saved=Path.Combine(Screen,"截图"), Wifi=Path.Combine(Root,"wireless control"), Memory=Path.Combine(Wifi,"devices.tsv");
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
        var prop=Path.Combine(Root,@"adb\source.properties");
        if(File.Exists(prop)) Version=Match(File.ReadAllText(prop),@"Pkg.Revision=([\d.]+)");
    }
    static void Save(){
        Directory.CreateDirectory(Wifi);
        File.WriteAllLines(Memory,known.Select(x=>x.Key+"\t"+x.Value+"\t"+(paused.Contains(x.Key)?"0":"1")+"\t"+(previousAddress.TryGetValue(x.Key,out var ep)?ep:"")).ToArray(),new UTF8Encoding(false));
    }
    static string Match(string s,string regex)=>Regex.Match(s,regex,RegexOptions.Multiline).Groups[1].Value;
    static int Num(string s){int n;return int.TryParse(s,out n)?n:0;}
    static double GiB(string s){long n;return long.TryParse(s,out n)?n/1048576.0:0;}
    static string Target(string a){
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
        psi.EnvironmentVariables["PATH"]=Path.GetDirectoryName(Adb)+";"+Screen+";"+Environment.GetEnvironmentVariable("PATH");
        return psi;
    }
    static string Run(string args,int timeout=5500,string input=null,string binary=null) {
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
            result.Add(new Port{Address=p[0],Status=p[1],Model=model.Length>0?model:null,Emulated=emu,Wifi=!emu&&(Regex.IsMatch(p[0],@":\d+$")||p[0].Contains("._adb-tls-connect."))});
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
    const string Query=@"shell ""getprop ro.serialno; settings get global device_name; getprop ro.product.manufacturer; getprop ro.product.model; getprop ro.build.version.release; getprop ro.build.version.sdk; wm size; wm density; df -k /data | tail -1; dumpsys battery; ip -o -4 addr show wlan0 2>/dev/null; echo wireless=$(settings get global adb_wifi_enabled)""";
    static Info Read(Port p){
        var data=Run(Target(p.Address)+Query,6500);
        var lines=data.Replace("\r","").Split('\n');
        if(lines.Length<6)throw new Exception("设备信息尚未就绪");
        var sn=lines[0].Trim();if(!safe.IsMatch(sn)||sn=="unknown"||sn=="null"||sn=="0123456789ABCDEF"||p.Emulated)sn=p.Address;
        var name=lines[1].Trim();if(name==""||name=="null")name=lines[3].Trim();
        var df=Regex.Match(data,@"(?m)^\S+\s+(\d+)\s+(\d+)\s+\d+\s+\d+%\s+/data");
        var size=Match(data,@"Override size: (\d+x\d+)");if(size=="")size=Match(data,@"Physical size: (\d+x\d+)");
        var lvl=Match(data,@"^\s*level: (\d+)");int scale=Num(Match(data,@"^\s*scale: (\d+)"));
        var res=size.Split('x');
        return new Info{Serial=sn,Name=name,Maker=lines[2].Trim(),Model=lines[3].Trim(),Android=lines[4].Trim(),Api=Num(lines[5]),
            Ip=Match(data,@"\binet ([\d.]+)/"),Wireless=data.Contains("wireless=1"),
            Dpi=Match(data,@"Physical density: (\d+)"),Size=res.Length==2?Math.Max(Num(res[0]),Num(res[1]))+" × "+Math.Min(Num(res[0]),Num(res[1])):"—",
            Level=lvl==""?-1:Num(lvl)*100/(scale>0?scale:100),Charge=Num(Match(data,@"^\s*status: (\d+)")),
            Temp=Num(Match(data,@"^\s*temperature: (-?\d+)")),
            Total=GiB(df.Groups[1].Value),Used=GiB(df.Groups[2].Value)};
    }
    public static List<Device> Group(List<Port> list){
        return list.GroupBy(p=>p.Key).Select(g=>new Device{Id=g.Key,Links=g.ToList()}).OrderByDescending(x=>x.Ready).ThenBy(x=>x.Label).ToList();
    }
    static bool ServiceLink(Discovery d,Port p)=>d.Address==p.Address||p.Address.StartsWith(d.Name+"._adb-tls-connect.");
    static List<Port> Poll(bool fresh) {
        var ports=ParseList(Run("devices -l",12000));
        foreach(var a in cache.Keys.ToList())if(!ports.Any(x=>x.Address==a&&x.Status=="device"))cache.Remove(a);
        foreach(var p in ports.Where(x=>x.Status=="device")){
            try{
                Info info;
                if(fresh||!cache.TryGetValue(p.Address,out info)||(DateTime.UtcNow-info.ReadAt).TotalSeconds>14)
                    cache[p.Address]=info=Read(p);
                p.Info=info;
            }catch{p.Status="offline";cache.Remove(p.Address);}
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
                if(live!=null){Remember(live.Key,d.Name,false,d.Address,ports);continue;}
                // Never dial unrelated LAN devices. Match a remembered service or an authorized USB identity and its WLAN address.
                var usb=ports.FirstOrDefault(p=>p.Ready&&!p.Wifi&&p.Info.Ip.Length>0&&d.Address.StartsWith(p.Info.Ip+":")&&d.Name.StartsWith("adb-"+p.Key+"-"));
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
            if(d!=null)Remember(port.Key,d.Name,true,d.Address,routes);
            else if(paused.Remove(port.Key))Save();
            return (pass==null?"已无线连接  ":"已配对并连接  ")+port.Info.Name;
        }
    }
    public static string Enable(Device d){
        lock(gate){
            if(d.Wired==null||d.Wired.Emulated)throw new Exception("请先通过 USB 授权，或选择无线配对");
            if(d.Wired.Info.Api<30)throw new Exception(" Android 11 以下请使用 USB");
            if(paused.Remove(d.Id))Save();
            var a=Target(d.Wired.Address);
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
            Run(Target(p.Address)+"exec-out screencap -p",17000,null,path);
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
        var psi=Config(Path.Combine(Screen,"scrcpy.exe"),args+" --window-title=\"Android • "+(otg?"OTG":p.Wifi?"Wi-Fi":"USB")+" • "+p.Address+"\"");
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
