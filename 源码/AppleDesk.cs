// Yun Link bindings for RayrenSX/iPhoneMirror 1.8.5 CoreApi.h (GPL-3.0-only).
// USB ids and AirPlay ids are separate namespaces. Never infer identity from a display name.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Interop;
using System.Windows.Media;
using System.Security.Cryptography;
using System.Text;

namespace DroidDesk {
internal sealed class AppleCore : IDisposable {
    const string Lib="iPhoneMirror.Core.dll";
    const CallingConvention C=CallingConvention.Cdecl;
    internal static readonly string Folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Apple");
    internal static readonly string AirHost=Path.Combine(Folder,@"Wireless\iPhoneMirror.WirelessHost.exe");
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    internal struct DeviceInfo {
        public uint Size,Version,Id,Port;
        public int State,Usb,Paired,Accessible;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)]public string Udid;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)]public string Name;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)]public string Product;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)]public string OS;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)]public string Transport;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=192)]public string Message;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct Options {
        public uint Size,Version,Width,Height,Fps;
        public int Audio;public float Volume;
        public uint UsbWidth,UsbHeight,UsbMode,Decoder,Output;
        internal static Options Make(bool wireless,bool sound)=>new Options{Size=(uint)Marshal.SizeOf(typeof(Options)),Version=18,Width=1920,Height=1080,Fps=60,Audio=sound?1:0,Volume=1f,UsbMode=wireless?0u:1u};
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    internal struct Status {
        public uint Size,Version;public int State;public uint Width,Height;
        public double Fps,Latency;public ulong Frames,AudioPackets;
        public uint Samples,Channels;public int Failure,Stage,Code;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=192)]public string Message;
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern IntPtr LoadLibraryEx(string path,IntPtr file,uint flags);
    [DllImport(Lib,CallingConvention=C)]static extern uint im_api_version();
    [DllImport(Lib,CallingConvention=C)]static extern int im_initialize();
    [DllImport(Lib,CallingConvention=C)]static extern void im_shutdown();
    [DllImport(Lib,CallingConvention=C)]static extern int im_refresh_devices_ex([In,Out]DeviceInfo[] devices,ref uint count,int refresh);
    [DllImport(Lib,CallingConvention=C)]static extern int im_refresh_wireless_devices([In,Out]DeviceInfo[] devices,ref uint count);
    [DllImport(Lib,CallingConvention=C,CharSet=CharSet.Unicode,ExactSpelling=true)]static extern int im_wireless_receiver_start_with_port(string name,string host,uint w,uint h,uint rate,uint port);
    [DllImport(Lib,CallingConvention=C)]static extern int im_wireless_receiver_get_status(out int running,out int ready);
    [DllImport(Lib,CallingConvention=C)]static extern void im_wireless_receiver_stop();
    [DllImport(Lib,CallingConvention=C,CharSet=CharSet.Unicode,ExactSpelling=true)]static extern int im_session_create(string id,ref Options o,out ulong session);
    [DllImport(Lib,CallingConvention=C,CharSet=CharSet.Unicode,ExactSpelling=true)]static extern int im_wireless_session_create(string id,ref Options o,out ulong session);
    [DllImport(Lib,CallingConvention=C)]internal static extern int im_session_stop(ulong session);
    [DllImport(Lib,CallingConvention=C)]internal static extern void im_session_destroy(ulong session);
    [DllImport(Lib,CallingConvention=C)]internal static extern int im_session_attach_preview(ulong session,IntPtr hwnd);
    [DllImport(Lib,CallingConvention=C)]internal static extern void im_session_detach_preview(ulong session,IntPtr hwnd);
    [DllImport(Lib,CallingConvention=C)]internal static extern int im_session_get_status(ulong session,ref Status status);
    [DllImport(Lib,CallingConvention=C)]internal static extern int im_session_force_preview_refresh(ulong session);
    static IntPtr library;
    bool disposed;
    public bool Air {get;private set;}
    public static void Check(int rc){
        if(rc==0)return;
        throw new IOException(rc==-9?"采集被驱动安全检查阻止。请改用 AirPlay。":rc==-10?"USB 尚未就绪，请解锁后再刷新。":
            rc==-4?"Apple USB 服务不可用，仍可使用 AirPlay。":rc==-7?"缺少采集后端，请检查 USB 驱动或使用 AirPlay。":
            rc==-8?"该设备正在投屏。":rc==-12?"USB 状态恢复异常，请检查设备并重新插线。":"苹果设备连接失败 ("+rc+")，请检查连接、权限和接收端口。");
    }
    public AppleCore(){
        var dll=Path.Combine(Folder,Lib);
        if(!File.Exists(dll))throw new IOException("未配置 iPhoneMirror 1.8.5 核心。请补齐 Apple 组件。");
        if(library==IntPtr.Zero)library=LoadLibraryEx(dll,IntPtr.Zero,0x100|0x800);
        if(library==IntPtr.Zero||im_api_version()!=18)throw new IOException("苹果投屏组件或运行库不匹配，需要 API 18 x64。");
        Check(im_initialize());
    }
    public DeviceInfo[] Devices(bool wireless){
        for(int j=0;j<3;j++){
            uint n=0;
            Check(wireless?im_refresh_wireless_devices(null,ref n):im_refresh_devices_ex(null,ref n,0));
            if(n==0)return new DeviceInfo[0];
            if(n>512)throw new IOException("设备数量异常");
            var devices=new DeviceInfo[n];
            for(int i=0;i<devices.Length;i++)devices[i].Size=(uint)Marshal.SizeOf(typeof(DeviceInfo));
            var result=wireless?im_refresh_wireless_devices(devices,ref n):im_refresh_devices_ex(devices,ref n,0);
            if(result==-3)continue;
            Check(result);
            return devices.Take((int)n).ToArray();
        }
        throw new IOException("设备列表变化，请刷新。");
    }
    public void Start(string name,int profile){
        if(!File.Exists(AirHost))throw new IOException("缺少无线接收组件");
        var busy=System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()
            .Where(e=>e.Port==5001||e.Port==7001||e.Port==7100).Select(e=>e.Port).Distinct().ToList();
        if(busy.Any())throw new IOException("接收端口 "+String.Join("、",busy)+" 已被占用。请先停止其他 AirPlay 接收，再重试。");
        uint w=new uint[]{1920,2880,1280,960}[profile],h=new uint[]{1080,2880,720,540}[profile];
        Check(im_wireless_receiver_start_with_port(name,AirHost,w,h,profile>=2?30u:60u,5001));Air=true;
    }
    public bool Ready(out bool running){
        Check(im_wireless_receiver_get_status(out int r,out int ready));running=r!=0;return running&&ready!=0;
    }
    public void Stop(){if(Air){im_wireless_receiver_stop();Air=false;}}
    public ulong Open(string id,bool wireless,bool sound){
        if(String.IsNullOrWhiteSpace(id)||wireless&&!Air)throw new IOException("请先重新连接设备");
        var o=Options.Make(wireless,sound);
        ulong session;
        Check(wireless?im_wireless_session_create(id,ref o,out session):im_session_create(id,ref o,out session));
        if(session==0)throw new IOException("未能创建投屏会话");
        return session;
    }
    public void Dispose(){if(!disposed){disposed=true;Stop();im_shutdown();}}
}

internal sealed class AppleItem {
    public string Key,Name,Product,Os,Id,ControlNote="";
    public bool Wireless,Framed=true;
    public string RouteText=>Label+" · "+Link+" · "+FileNames.Badge(Key);
    public AppleVideo Video;
    public AppleInput Input;
    public FrameModel Model;
    public Finish Finish;
    public AppleFrame Art;
    public DeviceBall Ball;
    public int Level=-1;
    public bool Transferring,ReadingPower;
    public DateTime PowerAt;
    public bool IsPad=>(Product??"").StartsWith("iPad")||Name.IndexOf("iPad",StringComparison.OrdinalIgnoreCase)>=0;
    public string Label=>String.IsNullOrEmpty(Name)?"Apple 设备":Name;
    public string Link=>Wireless?"AirPlay":"USB";
    public string Summary=>Input?.Ready==true?"键鼠已连接":Video!=null?"正在投屏":"已连接";
    public string ProfileKey=>Key.Substring(Key.IndexOf(':')+1);
}

internal partial class Desk {
    AppleCore apple;
    bool refreshingApple,updatingApple,searching;
    readonly DispatcherTimer appleTick=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
    readonly Dictionary<string,AppleItem> iosList=new Dictionary<string,AppleItem>();
    readonly string receiverName=ProductInfo.Name+" "+RandomId(2).ToUpperInvariant();
    AppleItem SelectedApple=>selected!=null&&iosList.TryGetValue(selected,out var currentIos)?currentIos:null;
    string AppleSignature=>string.Join(";",iosList.Values.Select(x=>x.Key+x.Label+x.Summary));
    string lastAppleKey,routeOrigin,routeTip;
    AppleItem[] alternateRows=new AppleItem[0];
    int usbTurn;
    ApplePeer[] paired=new ApplePeer[0];
    string ApplePref(AppleItem d)=>Path.Combine(Bridge.Wifi,"frame-"+d.ProfileKey+".ini");
    void SetupApple(){
        foreach(var id in new[]{"IosModels","IosColors","IosTargets","AppleQuality"}){
            var choice=Get<ComboBox>(id);
            choice.PreviewMouseWheel+=(s,e)=>{
                if(choice.IsDropDownOpen)return;
                e.Handled=true;
                var scroll=Get<ScrollViewer>(id=="AppleQuality"?"ApplePane":"AppleDetails");
                scroll.ScrollToVerticalOffset(scroll.VerticalOffset-e.Delta*.55);
            };
        }
        On("AppleRefresh",()=>RefreshApple(true));
        On("AppleList",()=>{
            var d=iosList.Values.FirstOrDefault(x=>x.Wireless)??iosList.Values.FirstOrDefault();
            if(d!=null)SelectApple(d);else Close();
        });
        On("AirToggle",()=>{
            try{
                if(apple==null)apple=new AppleCore();
                appleTick.Start();
                if(apple.Air){
                    foreach(var d in iosList.Values.Where(x=>x.Wireless).ToList())DropApple(d);
                    apple.Stop();
                }else apple.Start(receiverName,Get<ComboBox>("AppleQuality").SelectedIndex);
                PaintReceiver();RefreshApple(false);
            }catch(Exception ex){Set("AirPlayStatus",ex.Message);}
        });
        On("IosFile",()=>SendApple(SelectedApple,null));
        On("IosOpen",()=>OpenVideo(SelectedApple));
        On("IosAlternate",OpenAlternate);
        Get<ComboBox>("IosRoutes").DisplayMemberPath="RouteText";
        On("IosEnd",()=>SelectedApple?.Video?.Close());
        On("IosSnap",()=>{var shot=SelectedApple?.Video;if(shot==null)return;shot.SaveShot();Tell("已保存投屏截图");});
        On("IosControl",()=>ToggleControl(SelectedApple));
        On("IosFind",FindApplePeers);
        On("IosHome",async()=>{
            var control=SelectedApple?.Input;if(control?.Ready!=true)return;
            control.Home(true);await Task.Delay(75);control.Home(false);
        });
        On("IosWrite",()=>CopyApple(0));On("IosRead",()=>CopyApple(1));On("IosReadPng",()=>CopyApple(2));
        On("IosBall",()=>ToggleAppleBall(SelectedApple));
        On("IosAuto",()=>{
            var d=SelectedApple;if(d==null)return;
            d.Model=AppleFrame.Default(d.Input?.Target.productType??d.Product,d.IsPad);d.Finish=null;d.Framed=true;
            SetModel(d);ApplyFrame(d,true);
        });
        Get<ComboBox>("IosModels").SelectionChanged+=(s,e)=>{
            var d=SelectedApple;if(d==null||updatingApple||!(Get<ComboBox>("IosModels").SelectedItem is FrameModel m))return;
            d.Model=m;d.Finish=null;d.Framed=true;SetModel(d);ApplyFrame(d,true);
        };
        Get<ComboBox>("IosColors").SelectionChanged+=(s,e)=>{
            var d=SelectedApple;if(d==null||updatingApple||!(Get<ComboBox>("IosColors").SelectedItem is Finish f))return;
            d.Finish=f;d.Framed=true;Get<CheckBox>("IosFramed").IsChecked=true;ApplyFrame(d,true);
        };
        Get<CheckBox>("IosFramed").Click+=(s,e)=>{
            var d=SelectedApple;if(d==null||updatingApple)return;
            d.Framed=Get<CheckBox>("IosFramed").IsChecked==true;ApplyFrame(d,true);
        };
        appleTick.Tick+=(s,e)=>{
            if(apple==null)return;
            try{if(apple.Air)PaintReceiver();RefreshApple(++usbTurn%5==0);}
            catch(Exception ex){Set("AirPlayStatus",ex.Message);}
        };
        Window.Loaded+=(s,e)=>{
            if(!File.Exists(Path.Combine(AppleCore.Folder,"iPhoneMirror.Core.dll")))return;
            try{apple=new AppleCore();appleTick.Start();RefreshApple(true);}catch(Exception ex){Set("AppleStatus",ex.Message);}
        };
        Window.Closed+=(s,e)=>{
            appleTick.Stop();foreach(var d in iosList.Values.ToList())DropApple(d);
            if(!refreshingApple)apple?.Dispose();
        };
    }
    void DropApple(AppleItem d){
        iosList.Remove(d.Key);
        if(!d.Wireless&&keyboardVerified==UsbSetup.Key(d.Id)){
            keyboardVerified=null;
            RenderComponent(true,null);
            Set("KeyboardStatus","设备已断开，重新接入后请验证键鼠。");
        }
        d.Input?.Dispose();d.Input=null;d.Ball?.Close();d.Ball=null;d.Video?.Close();d.Video=null;d.Art=null;
        if(selected==d.Key){selected="";lastAppleKey=null;}
    }
    void PaintReceiver(){
        bool air=apple?.Air==true;
        Set("AppleLabel",air?"AirPlay · 已开启":"添加苹果设备");
        Get<ComboBox>("AppleQuality").IsEnabled=!air;
        Btn("AirToggle").Content=air?"停止 AirPlay 接收":"开启 AirPlay 接收";
        if(!air){Set("AirPlayStatus","接收已关闭");return;}
        bool ok=apple.Ready(out var running);
        Set("AirPlayStatus",ok?"接收名称  ·  "+receiverName:running?"正在启动  ·  "+receiverName:"接收未就绪，请检查 5001 / 7001 端口，停止后重试");
    }
    void OpenApple(){
        try{
            if(apple==null)apple=new AppleCore();
            appleTick.Start();PaintReceiver();RefreshApple(true);
        }catch(Exception ex){Set("AppleStatus",ex.Message);}
    }
    async void RefreshApple(bool usb){
        if(refreshingApple||apple==null||stopping)return;
        refreshingApple=true;
        try{
            string previous=AppleSignature;
            AppleCore.DeviceInfo[] wires=null;
            string usbIssue="";
            if(usb){
                try{wires=await Task.Run(()=>apple.Devices(false));}
                catch(Exception ex){usbIssue=ex.GetBaseException().Message;}
            }
            if(stopping)return;
            if(wires!=null)UpdateApple(wires.Where(d=>d.Usb!=0).ToArray(),false);
            var prior=iosList.Keys.ToArray();
            UpdateApple(apple.Air?apple.Devices(true):new AppleCore.DeviceInfo[0],true);
            var added=iosList.Values.Where(d=>d.Wireless&&!prior.Contains(d.Key)).ToArray();
            if(added.Length==1&&Open&&Get<ScrollViewer>("ApplePane").IsVisible&&!browsers.Any(v=>v.Running||v.Mounted)){
                SelectApple(added[0]);
            }
            if(previous!=AppleSignature||SelectedApple!=null||iosList.Count==0&&lastAppleKey!=null){
                if(File.Exists(Bridge.Adb))Draw();
                else{DrawList();Set("Count",iosList.Count.ToString());if(SelectedApple!=null)PaintApple(SelectedApple);}
            }
            Set("AppleStatus",usbIssue!=""?usbIssue:iosList.Count==0?"连接后，iPhone 与 iPad 会和安卓设备一起显示在左栏。":
                "左栏已显示 "+iosList.Count+" 台苹果设备。在「我的设备」中选中后即可投屏、设置颜色和控制。");
        }catch(Exception ex){Set("AppleStatus",ex.Message);}
        finally{refreshingApple=false;if(stopping)apple?.Dispose();}
    }
    void RestoreFrame(AppleItem d){
        d.Model=AppleFrame.Default(d.Input?.Target.productType??d.Product,d.IsPad);
        if(d.Model==null)return;
        try{
            if(!File.Exists(ApplePref(d)))return;
            var fields=File.ReadAllLines(ApplePref(d));
            if(fields.Length<3)return;
            d.Framed=fields[0]=="1";
            d.Model=AppleFrame.Models.FirstOrDefault(x=>x.id==fields[1])??d.Model;
            d.Finish=AppleFrame.Variants(d.Model).FirstOrDefault(x=>x.id==fields[2]);
        }catch(Exception ex)when(ex is IOException||ex is UnauthorizedAccessException){}
    }
    void UpdateApple(AppleCore.DeviceInfo[] devices,bool wireless){
        var seen=new HashSet<string>();
        foreach(var item in devices){
            if(string.IsNullOrWhiteSpace(item.Udid))continue;
            string key=(wireless?"air:":"iosusb:")+Digest((wireless?"air:":"usb:")+item.Udid);
            if(!seen.Add(key))continue;
            if(!iosList.TryGetValue(key,out var d)){
                d=new AppleItem{Key=key,Id=item.Udid,Name=item.Name,Wireless=wireless,Product=item.Product,Os=item.OS};
                RestoreFrame(d);
                iosList[key]=d;
                try{if(File.Exists(BallPref(d))&&File.ReadAllLines(BallPref(d)).Length==2)ToggleAppleBall(d);}catch(IOException){}
                if(!wireless&&item.Paired!=0)RefreshBattery(d);
            }
            d.Name=item.Name;d.Os=item.OS;d.Product=item.Product;
            if(d.PowerAt<DateTime.UtcNow.AddSeconds(-45)&&(d.Input?.Ready==true||!wireless&&item.Paired!=0))RefreshBattery(d);
            if(d.Ball!=null)d.Ball.UpdateApple(d.Label,d.Level,d.Input?.Ready==true);
        }
        foreach(var gone in iosList.Values.Where(x=>x.Wireless==wireless&&!seen.Contains(x.Key)).ToArray())DropApple(gone);
    }
    void AppendAppleRows(StackPanel list){
        foreach(var item in iosList.Values){
            var active=selected==item.Key;
            var button=new Button{Style=(Style)Window.Resources["Side"],Height=62,HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new Thickness(11,0,7,0),Margin=new Thickness(0,0,0,5),ToolTip=item.Label+"  ·  "+item.Link};
            if(active){button.Background=Color("#253D66");button.BorderBrush=Color("#375787");}
            var row=new DockPanel();
            row.Children.Add(new TextBlock{FontFamily=new FontFamily("Segoe MDL2 Assets"),Text=item.IsPad?"\uE70A":"\uE8EA",FontSize=21,Foreground=Color(active?"#81B4FF":"#ADC4E8"),Margin=new Thickness(1,0,11,0),VerticalAlignment=VerticalAlignment.Center});
            var label=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
            label.Children.Add(new TextBlock{Text=item.Label,TextTrimming=TextTrimming.CharacterEllipsis,FontSize=14,FontWeight=FontWeights.SemiBold,Foreground=Brushes.White});
            var status=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,5,0,0)};
            status.Children.Add(new System.Windows.Shapes.Ellipse{Width=6,Height=6,Fill=Color("#54DBAD"),Margin=new Thickness(0,0,7,0)});
            status.Children.Add(new TextBlock{Text=item.Link+" · "+item.Summary,Foreground=Color("#BDD0F1"),FontSize=12});
            label.Children.Add(status);row.Children.Add(label);button.Content=row;
            System.Windows.Automation.AutomationProperties.SetName(button,item.Label+" "+item.Link);
            button.Click+=(s,e)=>SelectApple(item);list.Children.Add(button);
        }
    }
    void DrawRoutes(AppleItem d){
        var possible=iosList.Values.Where(x=>x.Wireless!=d.Wireless&&
            (d.Product?.Contains(",")!=true||x.Product?.Contains(",")!=true||d.Product==x.Product)&&
            !(d.IsPad&&(x.Product??"").StartsWith("iPhone"))&&!(x.IsPad&&(d.Product??"").StartsWith("iPhone"))).ToArray();
        var combo=Get<ComboBox>("IosRoutes");
        if(routeOrigin!=d.Key||!possible.SequenceEqual(alternateRows)){
            var prior=routeOrigin==d.Key?combo.SelectedItem as AppleItem:null;
            if(routeOrigin!=d.Key)routeTip=null;
            alternateRows=possible;routeOrigin=d.Key;
            combo.ItemsSource=possible;
            combo.SelectedItem=possible.Contains(prior)?prior:null;
        }
        Show("IosRoutes",possible.Length>0);
        Btn("IosAlternate").Content=d.Wireless?"USB 有线投屏":"AirPlay 无线投屏";
        if(possible.Length>0&&combo.SelectedItem==null)
            Set("IosMetrics","切换前请从下方选择同一设备的另一条连接。");
        else if(routeTip!=null&&possible.Length==0)Set("IosMetrics",routeTip);
    }
    bool switchingApple;
    async void OpenAlternate(){
        var from=SelectedApple;
        if(from==null||installingCable||switchingApple)return;
        DrawRoutes(from);
        if(alternateRows.Length==0){
            if(from.Wireless){
                RefreshApple(true);
                routeTip="请用 USB 连接同一台设备，解锁并信任电脑。首次使用请安装投屏驱动。";
            }else{
                try{
                    if(apple==null)apple=new AppleCore();
                    if(!apple.Air)apple.Start(receiverName,Get<ComboBox>("AppleQuality").SelectedIndex);
                    appleTick.Start();PaintReceiver();
                    routeTip="在这台设备的控制中心打开「屏幕镜像」，选择 "+receiverName+"。";
                }catch(Exception ex){routeTip=ex.Message;}
            }
            Set("IosMetrics",routeTip);return;
        }
        var next=Get<ComboBox>("IosRoutes").SelectedItem as AppleItem;
        if(next==null||!alternateRows.Contains(next)||!iosList.ContainsKey(next.Key)){
            Get<ComboBox>("IosRoutes").IsDropDownOpen=true;return;
        }
        if(from.Transferring||next.Transferring){Tell("请等待设备文件传输结束后再切换。");return;}
        // AirPlay identifiers are not USB identities. No key/mouse permissions
        // or input streams are inherited when the user selects another route.
        OpenVideo(next);
        if(next.Video==null){Set("IosMetrics",next.ControlNote??"连接未就绪");return;}
        var target=next.Video;
        switchingApple=true;Btn("IosAlternate").IsEnabled=false;
        try{
            for(int i=0;i<100&&next.Video==target&&target.Presented==0&&!stopping;i++)await Task.Delay(100);
            if(stopping||SelectedApple!=from||from.Transferring)return;
            if(next.Video!=target||target.Presented==0){
                Set("IosMetrics","新通道未收到画面，请检查手机连接。原投屏仍保留。");return;
            }
            if(from.Video!=null)from.Video.Close();
            else if(from.Input!=null){from.Input.Dispose();from.Input=null;}
            SelectApple(next);
        }finally{switchingApple=false;Btn("IosAlternate").IsEnabled=true;}
    }
    void SelectApple(AppleItem d){
        if(!iosList.ContainsKey(d.Key))return;
        if(Window.WindowState==WindowState.Minimized)Window.WindowState=WindowState.Normal;
        Window.Activate();Close();selected=d.Key;Draw();SavePrefs();
        Get<ScrollViewer>("AppleDetails").ScrollToTop();
    }
    void PaintApple(AppleItem d){
        if(d!=SelectedApple||stopping)return;
        var changed=lastAppleKey!=d.Key;
        var recover=d.Model==null&&AppleFrame.Models.Length>0;
        if(recover)RestoreFrame(d);
        if(changed||recover){
            SetModel(d);ApplyFrame(d,false);
        }
        if(changed){
            lastAppleKey=d.Key;SetControlChoices(d);
            if(d.Wireless&&paired.Length==0&&!searching)FindApplePeers();
        }
        var active=d.Video!=null;var control=d.Input?.Ready==true;
        if(d.Input?.IsClosed==true&&d.ControlNote=="")d.ControlNote="控制通道已停止";
        Set("IosName",d.Label);
        Set("IosTransport",d.Link+" · "+d.Summary);
        Set("IosModel",(d.IsPad?"iPadOS":"iOS")+"  "+(d.Input?.Target.osVersion??d.Os)+(d.Level>=0?" · "+d.Level+"%":""));
        Set("IosMetrics",d.Video?.Metrics??(d.Wireless?"已接收 AirPlay，点击无线投屏查看画面。":"点击 USB 有线投屏，或开启 AirPlay 接收。"));
        Btn("IosFile").IsEnabled=!d.Transferring;
        Btn("IosOpen").Content=(active?"查看 ":"")+(d.Wireless?"AirPlay 无线投屏":"USB 有线投屏");
        DrawRoutes(d);
        Btn("IosEnd").IsEnabled=Btn("IosSnap").IsEnabled=active;
        Btn("IosBall").Content=d.Ball==null?"显示悬浮球":"隐藏悬浮球";
        Btn("IosControl").Content=d.Input==null||d.Input.IsClosed?"开启键鼠":control?"停止控制":"取消连接";
        var locked=d.Input!=null&&!d.Input.IsClosed;
        Btn("IosControl").IsEnabled=locked||Get<ComboBox>("IosTargets").Items.Count>0;
        Get<ComboBox>("IosTargets").IsEnabled=!locked;
        Btn("IosFind").IsEnabled=!locked&&!searching;
        Set("IosControlHint",locked?d.Input.State+"  ·  "+d.Input.Target.Display+(d.ControlNote==""?"":"\n"+d.ControlNote):d.ControlNote!=""?d.ControlNote:searching?
            "正在查找已配对的控制目标…":"请核对控制目标后开启。需已信任、开发者模式及可用的 Apple HID 服务，AirPlay 不会自动授权。");
        Show("IosClipActions",control);
        Set("Notice",d.ControlNote!=""?d.ControlNote:control?"仅在投屏窗口获得焦点时接收键鼠输入":"请确认设备身份，投屏和控制分别授权");
    }
    void SetModel(AppleItem d){
        updatingApple=true;
        try{
            var models=Get<ComboBox>("IosModels");var finishes=Get<ComboBox>("IosColors");
            models.ItemsSource=AppleFrame.Models;models.SelectedItem=d.Model;
            var colors=AppleFrame.Variants(d.Model);finishes.ItemsSource=colors;
            d.Finish=colors.FirstOrDefault(f=>f.id==d.Finish?.id)??colors.FirstOrDefault(f=>f.id==d.Model?.defaultColorId)??colors.FirstOrDefault();
            finishes.SelectedItem=d.Finish;Get<CheckBox>("IosFramed").IsChecked=d.Framed;
        }finally{updatingApple=false;}
    }
    void ApplyFrame(AppleItem d,bool save){
        try{
            if(d.Model==null||d.Finish==null){
                d.Art=null;Get<Image>("IosShell").Source=null;
                d.Video?.SetFrame(null);
                Set("IosFrameHint","暂未找到机身素材。请将完整的 Apple 文件夹放在程序旁，补齐后自动恢复。");
                return;
            }
            d.Art=new AppleFrame(d.Model,d.Finish);
            Get<Image>("IosShell").Source=d.Art.Art;
            var preview=Get<Grid>("IosDevicePreview");
            preview.Width=d.Art.Bounds.frameWidth;preview.Height=d.Art.Bounds.frameHeight;
            var plate=(System.Windows.Shapes.Rectangle)preview.Children[0];
            plate.Margin=new Thickness(d.Art.Bounds.screenX,d.Art.Bounds.screenY,
                d.Art.Bounds.frameWidth-d.Art.Bounds.screenWidth-d.Art.Bounds.screenX,d.Art.Bounds.frameHeight-d.Art.Bounds.screenHeight-d.Art.Bounds.screenY);
            plate.OpacityMask=new ImageBrush(d.Art.Mask);
            d.Video?.SetFrame(d.Framed?d.Art:null);
            Set("IosFrameHint",d.Framed?
                "按所选机型保留屏幕开孔和圆角。颜色仅用于电脑显示。":"已隐藏边框，按原画显示。");
            if(save){
                Directory.CreateDirectory(Bridge.Wifi);
                File.WriteAllLines(ApplePref(d),new[]{d.Framed?"1":"0",d.Model?.id??"",d.Finish?.id??""});
            }
        }catch(Exception ex){Set("IosFrameHint","无法应用机身设置："+ex.Message);}
    }
    void OpenVideo(AppleItem d){
        if(d==null||!iosList.ContainsKey(d.Key))return;
        if(d.Video!=null){d.Video.WindowState=WindowState.Normal;d.Video.Activate();return;}
        ulong id=0;
        try{
            d.ControlNote="";id=apple.Open(d.Id,d.Wireless,audio);
            var v=new AppleVideo(d.Label,id,d.Wireless,msg=>{d.ControlNote=msg;Tell(msg,true);},()=>SelectApple(d),()=>d.Input,neural);
            d.Video=v;
            if(d.Framed&&d.Art==null&&d.Model!=null){
                d.Finish=d.Finish??AppleFrame.Variants(d.Model).FirstOrDefault();
                if(d.Finish!=null)d.Art=new AppleFrame(d.Model,d.Finish);
            }
            v.SetFrame(d.Framed?d.Art:null);
            v.Closed+=(s,e)=>{d.Video=null;d.Input?.Dispose();d.Input=null;if(!stopping){DrawList();PaintApple(d);}};
            v.Show();DrawList();PaintApple(d);
        }catch(Exception ex){
            if(d.Video!=null){d.Video.Release();d.Video=null;}else if(id!=0){AppleCore.im_session_stop(id);AppleCore.im_session_destroy(id);}
            d.ControlNote=ex.Message;PaintApple(d);
            if(!d.Wireless)Set("IosMetrics",ex.Message+" 可在驱动设置检查这台设备。");
        }
    }
}

}
