using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Threading.Tasks;
using System.Threading;
using System.Runtime.InteropServices;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using QRCoder;
using Brushes=System.Windows.Media.Brushes;

[assembly:AssemblyTitle(DroidDesk.ProductInfo.Name)]
[assembly:AssemblyDescription(DroidDesk.ProductInfo.Description)]
[assembly:AssemblyVersion(DroidDesk.ProductInfo.NumericVersion+".0")]
[assembly:AssemblyFileVersion(DroidDesk.ProductInfo.NumericVersion+".0")]
[assembly:AssemblyInformationalVersion(DroidDesk.ProductInfo.Version)]
[assembly:System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly:AssemblyProduct(DroidDesk.ProductInfo.Name)]

namespace DroidDesk {
internal static class Program {
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern uint RegisterWindowMessage(string msg);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd,uint msg,IntPtr wp,IntPtr lp);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    internal static readonly uint ActivateMessage=RegisterWindowMessage("AndroidDesk_Activate_2F28C19A_Link");
    #if LOCAL_TEST
    const string Single=@"Local\AndroidDesk-C42DF3E2-Lab122R5";
#else
    // Activation below targets the same executable. Match that scope for parallel installations.
    static string Single {
        get {
            using(var sha=SHA256.Create()){
                var path=Assembly.GetExecutingAssembly().Location.ToUpperInvariant();
                return @"Local\AndroidDesk-C42DF3E2-Link-"+BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(path)));
            }
        }
    }
#endif
    static readonly string[] commands={"--home","--wireless","--usb","--mirror","--hid","--otg","--terminal","--wifi-mirror","--usb-mirror","--usb-hid","--wifi-hid","--wireless-terminal","--usb-terminal","--airplay"};
    public static void ResolveQR(){
        AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>{
            if(new AssemblyName(e.Name).Name!="QRCoder")return null;
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("QRCoder.dll"))
            using(var m=new MemoryStream()){stream.CopyTo(m);return Assembly.Load(m.ToArray());}
        };
    }
    [STAThread] public static void Main(string[] args) {
#if HOST_CHECK
        Environment.ExitCode = args.Length == 1 && args[0] == "--verify-host" ? HostCore.Verify() : 2;
        return;
#else
        LocalFileEndpoint.EnableLongPaths();
        ResolveQR();
        int cmd=Math.Max(0,Array.IndexOf(commands,args.FirstOrDefault()));
        bool fresh;
        using(var guard=new Mutex(true,Single,out fresh)){
            if(!fresh){
                var me=Process.GetCurrentProcess();
                for(int i=0;i<25;i++){
                    foreach(var p in Process.GetProcessesByName(me.ProcessName)){
                        if(p.Id==me.Id||p.SessionId!=me.SessionId||p.MainWindowHandle==IntPtr.Zero)continue;
                        try{if(!string.Equals(p.MainModule.FileName,me.MainModule.FileName,StringComparison.OrdinalIgnoreCase))continue;}catch{continue;}
                        PostMessage(p.MainWindowHandle,ActivateMessage,(IntPtr)cmd,IntPtr.Zero);
                        SetForegroundWindow(p.MainWindowHandle);
                        return;
                    }
                    Thread.Sleep(100);
                }
                return;
            }
            try {
                var app=new Application();
                var main=new Desk(cmd);
#if LOCAL_TEST
                if(args.Length==3&&args[0]=="--verify-core"){
                    main.StartCoreCheck(args[1],args[2]);
                }
#endif
                app.Run(main.Window);
            }catch(Exception ex){MessageBox.Show(ex.GetBaseException().Message,ProductInfo.Name,MessageBoxButton.OK,MessageBoxImage.Warning);}
        }
#endif
    }
}

internal partial class Desk {
    public readonly Window Window;
    Snapshot data=new Snapshot();
    Device current;
    bool preferUSB=false, busy=false, polling=false, redraw=false, pairBusy=false, audio=true, hid=false;
    int quality=0,draft=0,tab=0,pending;
    string selected="",listVersion="",qrName="",qrPassword="",serviceStamp="",lastFill="";
    DateTime expires, noticeUntil;
    bool resolvingQr;
    PairedOffline waiting;
    readonly string prefs=Path.Combine(Bridge.Screen,"settings.ini");
#if LOCAL_TEST
    bool autoUpdates=false;
#else
    bool autoUpdates=true;
#endif
    bool checkingUpdate;
    readonly List<FileManagerWindow> browsers=new List<FileManagerWindow>();
    internal void BrowseFiles(bool send){
        if(SelectedApple!=null){if(send)SendApple(SelectedApple,null);else BrowseApple(SelectedApple);return;}
        if(!File.Exists(Bridge.Adb)){ChooseDeviceTools();return;}
        var port=Route;
        if(port==null){
            Tell("请先选择已授权的设备",true);
            return;
        }
        var view=browsers.FirstOrDefault(x=>!fixedViews.Contains(x)&&x.Active&&x.Bound.Same(port));
        if(view==null){
            view=new FileManagerWindow(Window,port,()=>Route);
            view.Observe(port,data);
            browsers.Add(view);
            view.Window.Closed+=(s,e)=>browsers.Remove(view);
            view.Window.Show();
        }
        if(view.Window.WindowState==WindowState.Minimized)view.Window.WindowState=WindowState.Normal;
        view.Window.Activate();
        if(send)view.SendFiles();
    }
    readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2.5)};
    T Get<T>(string name) where T:class=>(T)Window.FindName(name);
    TextBlock Txt(string name)=>Get<TextBlock>(name);
    Button Btn(string name)=>Get<Button>(name);
    void Set(string key,string val){var t=Txt(key);t.Text=val??"";t.ToolTip=val;}
    void On(string key,Action action){Btn(key).Click+=(o,e)=>{try{action();}catch(Exception ex){Tell(ex.GetBaseException().Message,true);}};}
    void Show(string key,bool visible)=>Get<UIElement>(key).Visibility=visible?Visibility.Visible:Visibility.Collapsed;
    bool Open=>Get<Grid>("Shade").Visibility==Visibility.Visible;
    bool Pairing=>Open&&Get<StackPanel>("WirelessPane").Visibility==Visibility.Visible;
    static SolidColorBrush Color(string s){var b=(SolidColorBrush)new BrushConverter().ConvertFromString(s);b.Freeze();return b;}
    static string RandomId(int n){
        var bytes=new byte[n];
        using(var rng=RandomNumberGenerator.Create())rng.GetBytes(bytes);
        return BitConverter.ToString(bytes).Replace("-","").ToLowerInvariant();
    }
    public Desk(int cmd){
        pending=cmd;
        using(var resource=Assembly.GetExecutingAssembly().GetManifestResourceStream("Panel.xaml"))
            Window=(Window)XamlReader.Load(resource);
        Window.Title=ProductInfo.Name+"  ·  "+ProductInfo.Version;
        Set("Edition","Windows   /   "+ProductInfo.Version);
        Set("AboutProduct",ProductInfo.Name+" "+ProductInfo.Version+" · YunxinZeng · 开源许可见随附声明\n"+ProductInfo.Description);
        var work=SystemParameters.WorkArea;
        Window.MinHeight=Math.Min(work.Height,Window.MinHeight);
        Window.MinWidth=Math.Min(work.Width,Window.MinWidth);
        if(work.Height<735||work.Width<1000)Window.WindowState=WindowState.Maximized;
        Window.SizeChanged+=(s,e)=>{
            double budget=Math.Max(160,Window.ActualHeight-140);
            Get<DockPanel>("SettingsPane").MaxHeight=Math.Min(510,budget);
            Get<ScrollViewer>("ApplePane").MaxHeight=Math.Min(490,budget);
            Get<ScrollViewer>("CompanionPane").MaxHeight=Math.Min(500,budget);
            Get<ScrollViewer>("FramePane").MaxHeight=Math.Min(510,budget);
            Get<ScrollViewer>("DriverPane").MaxHeight=Math.Min(495,budget);
            Get<DockPanel>("PcPane").MaxHeight=Math.Min(515,budget);
        };
        LoadPrefs();
        SetupCompanions();
        SetupAndroidFrame();SetupComponents();SetupCable();
        Set("Service","ADB  "+Bridge.Version+"   启动中");
        Window.SourceInitialized+=(s,e)=>{
            var h=HwndSource.FromHwnd(new WindowInteropHelper(Window).Handle);
            h.AddHook((IntPtr handle,int msg,IntPtr wp,IntPtr lp,ref bool handled)=>{
                if(msg==Program.ActivateMessage){
                    handled=true;
                    Window.Dispatcher.BeginInvoke(new Action(()=>{if(Window.WindowState==WindowState.Minimized)Window.WindowState=WindowState.Normal;Window.Activate();Command(wp.ToInt32());}));
                }
                return IntPtr.Zero;
            });
        };
#if LINK_CHECK
        if(!LinkCheck.OfflineDock&&!LinkCheck.LiveDock)
#endif
            Window.Loaded+=(s,e)=>{Refresh(true);timer.Start();RestoreNetwork();if(autoUpdates)CheckUpdate(false);};
        Window.Closing+=(s,e)=>{
            StopDockAuto();
            if(iosList.Values.Any(d=>d.Transferring)){
                e.Cancel=true;Tell("请先完成苹果设备的文件操作并关闭文件窗口",true);return;
            }
            if(browsers.Any(x=>x.Running)){
                e.Cancel=true;
                foreach(var browser in browsers.Where(x=>x.Running).ToList())browser.Window.Close();
                Tell("请等待传输安全停止后再退出");
            }
        };
        Window.Closed+=(s,e)=>{
            timer.Stop();qrPassword=null;
            foreach(var session in pcDesktops.Values.ToArray())session.Close();
        };
        timer.Tick+=(s,e)=>Refresh();
        Window.PreviewKeyDown+=(s,e)=>{
            if(!Open&&e.Key==Key.E&&Keyboard.Modifiers==ModifierKeys.Control){BrowseFiles(false);e.Handled=true;}
            if(e.Key==Key.F5){Refresh(true);e.Handled=true;}
            if(e.Key==Key.Escape&&Open){DismissPane();e.Handled=true;}
            if(e.Key==Key.Enter&&Pairing&&tab!=0&&!pairBusy){Submit();e.Handled=true;}
        };
        On("Files",()=>BrowseFiles(false));On("SendFiles",()=>BrowseFiles(true));
        On("Pair",()=>Pane(File.Exists(Bridge.Adb)?0:3));On("NewWireless",()=>Pane(File.Exists(Bridge.Adb)?0:3));On("NewUSB",()=>{if(File.Exists(Bridge.Adb))Pane(2);else ChooseDeviceTools();});
        On("Folder",()=>Browse(Bridge.Root));On("Album",()=>Browse(Bridge.Saved));
        On("Scan",()=>Refresh(true));On("Mirror",()=>Mirror());On("Options",()=>Pane(1));
        SetupAccess();
        On("DockDesktop",()=>LaunchDock(Route,Bridge.DockEntry.Desktop));
        SetupDesktop();
        On("DockMenu",()=>DockShortcuts(Route).IsOpen=true);
        On("DockStop",()=>StopDockAuto("已停止自动全屏。"));
        On("Console",()=>{if(Route!=null)Bridge.Terminal(Route);});
        On("Shot",()=>{var port=Route;if(port!=null)Run(()=>Bridge.Capture(port));});
        On("AirAction",()=>{
            var d=current;if(d==null)return;
            if(d.Wireless!=null)Run(()=>Bridge.Disconnect(d));
            else if(d.Wired!=null&&!d.Wired.Emulated&&d.Info.Api>=30){preferUSB=false;SavePrefs();Run(()=>Bridge.Enable(d));}
            else Pane(0);
        });
        On("CableAction",()=>{if(current?.Wired==null||current.Wired==Route)Pane(2);else{preferUSB=true;SavePrefs();Draw();Tell("已优先使用 USB，后续投屏和命令将使用有线连接");}});
        On("PreferWifi",()=>Preference(false));
        On("PreferUSB",()=>Preference(true));
        On("ClosePane",DismissPane);On("UsbOK",()=>{Close();Refresh(true);});
        On("CheckUpdate",()=>CheckUpdate(true));
        On("OpenRelease",()=>Process.Start(new ProcessStartInfo(ProductInfo.Releases){UseShellExecute=true}));
        On("SaveOptions",()=>{
            if(Get<CheckBox>("Neural").IsChecked==true && !ImeRelay.NeuralReady){
                Set("NeuralHelp","请点击「一键安装」，完成后保存。");return;
            }
            neural=Get<CheckBox>("Neural").IsChecked==true;
            basicKeys=Get<CheckBox>("BasicKeys").IsChecked==true;
            quality=draft;
            audio=Get<CheckBox>("Audio").IsChecked==true;
            hid=Get<CheckBox>("Hid").IsChecked==true;
            autoUpdates=Get<CheckBox>("AutoUpdates").IsChecked==true;
            SavePrefs();
            Close();
            Tell("设置已保存");
        });
        On("Otg",()=>{Close();Mirror(true);});
        for(int t=0;t<3;t++){int j=t;On("Tab"+j,()=>Switch(j));On("Quality"+j,()=>{draft=j;PaintChoice("Quality",draft);});}
        On("SendCode",Submit);On("NewQR",MakeQR);
    }
    void Command(int c){
        if(busy||pairBusy){Tell("操作进行中，请稍候");return;}
        if(c==0){Close();return;}
        if(c==13){Pane(5);if(apple!=null&&!apple.Air)Btn("AirToggle").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));return;}
        if(c==3&&SelectedApple!=null){OpenVideo(SelectedApple);return;}
        if(!File.Exists(Bridge.Adb)){Tell("请先在设备总览点「选择设备工具」接入 ADB。",true);return;}
        if(c==1){Pane(0);return;}
        if(c==2){Pane(2);return;}
        if(current?.Ready!=true){if(c==7||c==10||c==11)Pane(0);else Tell("请先连接并选择要控制的安卓设备",true);return;}
        Close();
        if(c==3)Mirror();else if(c==4)Mirror(false,true);else if(c==5)Mirror(true);
        else if(c==6)Bridge.Terminal(Route);
        else if(c==7||c==8)Mirror(false,false,c);
        else if(c==9||c==10)Mirror(false,true,c==9?8:7);
        else if(c==11||c==12){
            var p=c==11?current.Wireless:current.Wired;
            if(p!=null)Bridge.Terminal(p);else if(c==11)Pane(0);else Pane(2);
        }
    }
    void Preference(bool usb){preferUSB=usb;SavePrefs();Draw();Tell((usb?"USB":"无线")+" 优先，连接不可用时自动选择另一条通道");}
    void LoadPrefs(){
        if(!File.Exists(prefs))return;
        var p=File.ReadAllLines(prefs);
        if(p.Length<4)return;
        if(int.TryParse(p[0],out var q)&&q>=0&&q<3)quality=q;
        audio=p[1]=="1";hid=p[2]=="1";preferUSB=p[3]=="1";
        if(p.Length>4)selected=p[4];
        if(p.Length>5)autoUpdates=p[5]=="1";
        neural=p.Length>6&&p[6]=="1";basicKeys=p.Length>7&&p[7]=="1";
    }
    void SavePrefs(){
        Directory.CreateDirectory(Bridge.Screen);
        File.WriteAllLines(prefs,new[]{quality.ToString(),audio?"1":"0",hid?"1":"0",preferUSB?"1":"0",selected,autoUpdates?"1":"0",neural?"1":"0",basicKeys?"1":"0"});
    }
    async void CheckUpdate(bool manual){
        if(checkingUpdate)return;
        checkingUpdate=true;
        Btn("CheckUpdate").IsEnabled=false;
        Set("UpdateStatus","正在检查…");
        try{
            var tag=await Task.Run(()=>{
                var request=System.Net.WebRequest.CreateHttp(ProductInfo.ReleaseApi);
                request.UserAgent=ProductInfo.UserAgent;
                request.Timeout=8000;
                request.ReadWriteTimeout=8000;
                using(var response=request.GetResponse())
                using(var stream=response.GetResponseStream())
                using(var reader=new StreamReader(stream)){
                    return Regex.Match(reader.ReadToEnd(),
                        "\\\"tag_name\\\"\\s*:\\s*\\\"v(\\d+\\.\\d+\\.\\d+)\\\"").Groups[1].Value;
                }
            });
            if(!Version.TryParse(tag,out var newest))throw new FormatException();
            var installed=Assembly.GetExecutingAssembly().GetName().Version;
            bool available=newest>new Version(installed.Major,installed.Minor,installed.Build);
            string message=available?"发现新版本 v"+tag+"，请打开发布页下载":"当前已是最新版本";
            Set("UpdateStatus",message);
            if(available&&!manual)Tell(message);
        }catch(Exception ex) when(ex is System.Net.WebException||ex is IOException||ex is FormatException){
            Set("UpdateStatus","暂时无法检查更新，可直接打开 GitHub 发布页");
        }finally{
            checkingUpdate=false;
            Btn("CheckUpdate").IsEnabled=true;
        }
    }
    static void Browse(string p){ Directory.CreateDirectory(p); Process.Start("explorer.exe","\""+p.TrimEnd('\\')+"\"");}
    internal Port Route=>current?.Route(preferUSB);
    void Tell(string text,bool error=false){
        Set("Notice",text);
        Txt("Notice").Foreground=Color(error?"#B74034":"#41618E");
        noticeUntil=DateTime.UtcNow.AddSeconds(error?12:6);
    }
    void ChooseDeviceTools(){
        var picker=new Microsoft.Win32.OpenFileDialog{
            Filter="Android 调试桥 (adb.exe)|adb.exe",Title=@"仅本次使用 · 请选择可信 Yun Link 工具目录中的 adb\adb.exe",
            CheckFileExists=true,Multiselect=false
        };
        if(picker.ShowDialog(Window)!=true)return;
        if(File.Exists(Bridge.Adb)||polling||busy||pairBusy)return;
        Bridge.UseDeviceTools(picker.FileName);
        noticeUntil=DateTime.MinValue;
        Set("Notice","本次已接入设备工具，正在查找已授权设备");
        Refresh(true);
    }
    bool toolsMissing;
    async void Refresh(bool force=false){
        if(polling||busy||pairBusy){if(force)redraw=true;return;}
        if(!File.Exists(Bridge.Adb)){
            if(!toolsMissing){
                current=null;listVersion="";toolsMissing=true;
                SyncCompanions(null);
                foreach(var view in browsers)view.Observe(null);
                var list=Get<StackPanel>("DeviceList");
                list.Children.Clear();
                var connect=new Button{Style=(Style)Window.Resources["Side"],Content="接入 ADB 设备工具"};
                connect.Click+=(sender,args)=>Btn("NewUSB").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                list.Children.Add(connect);
                Controls();
            }
            Set("Count","0");
            Show("Welcome",true);Show("Details",false);Show("LinkCard",false);
            Set("Service","局域网模式   ·   免调试");
            Show("Pair",false);Set("NewWirelessText","连接我的电脑");
            Set("NewUSBText","选择设备工具");
            Btn("Files").IsEnabled=true;
            PaintLanHome();
            if(iosList.Count>0){
                data=new Snapshot();DrawList();Set("Count",iosList.Count.ToString());
                if(SelectedApple!=null){Show("Welcome",false);Show("AppleDetails",true);PaintApple(SelectedApple);}
            }else Show("AppleDetails",false);
            if(force)Tell("文件管理、投屏和截图需要 ADB，请点「选择设备工具」。");
            return;
        }
        if(toolsMissing){toolsMissing=false;Bridge.ReadVersion();}
        Show("Pair",true);Set("PairText","无线连接");Set("NewWirelessText","无线连接");Set("NewUSBText","USB 接入方法");
        polling=true;
        if(force)Btn("Scan").IsEnabled=false;
        try {
            var pendingPair=waiting;
            data=await Task.Run(()=>Bridge.Scan(force,pendingPair));
            Set("Service","ADB  "+Bridge.Version+"   ·   运行中");
            Get<System.Windows.Shapes.Ellipse>("ServerLight").Fill=Color("#57DCB3");
            Draw();
            if(Pairing)UpdatePair();
            if(pending!=0){var c=pending;pending=0;Command(c);}
        }catch(Exception ex){
            StopDockAuto();
            foreach(var view in browsers)view.Observe(null);
            SyncCompanions(null);
            Set("Service","ADB 未响应");
            Get<System.Windows.Shapes.Ellipse>("ServerLight").Fill=Color("#FF967D");
            Tell(ex.GetBaseException().Message,true);
        }finally{polling=false;Btn("Scan").IsEnabled=true;if(redraw){redraw=false;Refresh(true);}}
    }
    async void Run(Func<string> fn){
        if(busy)return;
        busy=true;Controls(); Tell("正在与设备通信…");
        try{Tell(await Task.Run(fn));}
        catch(Exception ex){Tell(ex.GetBaseException().Message,true);}
        finally{busy=false;Controls();Refresh(true);}
    }
    readonly Dictionary<string,WirelessDesktop> pcDesktops=new Dictionary<string,WirelessDesktop>();
    async void WirelessDock(Port port){
        if(busy)return;
        if(!DesktopSelected(port)||port.Epoch?.Alive!=true){
            Tell("请选择已授权的 USB 或无线调试设备。",true);return;
        }
        var key=port.Key;
        var existing=RunningDesktop(port);
        if(existing!=null){
            RevealMirror(existing.Window);Tell("已打开虚拟桌面。保存工作后关闭投屏窗口即可断开。");return;
        }
        var size=SavedDesktop(port);
        busy=true;Controls();
        Tell("正在创建独立虚拟桌面并启用 ADB 外屏控制。可从安卓桌面菜单停止服务。");
        bool sound=audio;
        bool Same()=>!Window.Dispatcher.HasShutdownStarted&&Window.Dispatcher.Invoke(()=>Window.IsLoaded&&DesktopSelected(port));
        try{
            var session=await Task.Run(()=>WirelessDesktop.Start(port,sound,size,Same));
            if(!Window.IsLoaded||!DesktopSelected(port)){session.Close();session.Window.Dispose();return;}
            pcDesktops[key]=session;
            session.Watch(()=>Window.Dispatcher.BeginInvoke(new Action(()=>{
                if(pcDesktops.TryGetValue(key,out var old)&&old==session){
                    pcDesktops.Remove(key);
                    if(Window.IsLoaded){
                        Controls();
                        if(current?.Id==key)Tell("虚拟桌面已断开。平板外屏控制可在安卓桌面菜单停止。");
                    }
                }
                session.Window.Dispose();
            })));
            if(session.ControlReady)
                Tell("已连接  ·  初始 "+session.Initial.Label+"  ·  "+(size.Flex?"拖动边缘调整桌面":"固定分辨率")+"  ·  左 Alt + F 全屏");
            else Tell("可用电脑键鼠控制。"+session.ControlNotice,true);
        }catch(Exception ex){Tell(ex.GetBaseException().Message,true);}
        finally{busy=false;if(Window.IsLoaded)Controls();}
    }
    void LaunchDock(Port target,Bridge.DockEntry entry){
        if(target?.Same(Route)!=true||target.Epoch?.Alive!=true){Tell("设备已改变，请重新选择",true);return;}
        Run(()=>Bridge.OpenDock(target,entry));
    }
    void ChangeDockControl(Port target,DockControl.Action action){
        bool Selected()=>Window.IsLoaded&&target?.Same(Route)==true&&target.Epoch?.Alive==true;
        if(!Selected()){Tell("设备已改变，请重新选择",true);return;}
        Run(()=>DockControl.Request(target,action,()=>Window.Dispatcher.Invoke(Selected)));
    }
    void FullscreenExternalApp(Port target){
        bool Selected()=>Window.IsLoaded&&target?.Same(Route)==true&&target.Epoch?.Alive==true;
        if(!Selected()){Tell("设备已改变，请重新选择",true);return;}
        Run(()=>DockWindow.Request(target,task=>Window.Dispatcher.Invoke(()=>Selected()&&
            MessageBox.Show(Window,task.Prompt,"外屏应用全屏 · ADB 高级模式",MessageBoxButton.YesNo,
                MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes),
            ()=>Window.Dispatcher.Invoke(Selected)));
    }
    CancellationTokenSource dockAuto;
    Port dockAutoPort;
    void StopDockAuto(string notice=null){
        if(dockAuto==null)return;
        var source=dockAuto;
        dockAuto=null;dockAutoPort=null;
        source.Cancel();
        Show("DockStop",false);
        if(notice!=null)Tell(notice);
    }
    async void StartDockAuto(Port target){
        bool Selected()=>Window.IsLoaded&&target?.Same(Route)==true&&target.Epoch?.Alive==true;
        if(!Selected()){Tell("设备已改变，请重新选择",true);return;}
        if(dockAuto!=null||busy)return;
        if(MessageBox.Show(Window,"为所选设备 “"+target.Info.Name+"” 开启本次自动全屏？\n\n"+
            "每约 1.5 秒通过 ADB 查询一次 Yun Link 的短时外屏请求，会增加少量耗电和网络使用。"+
            "仅对从安卓桌面新打开且正在实体外屏前台的普通应用尝试全屏一次。窗口变化可能使应用重新载入。\n\n"+
            "可随时点击「停止自动全屏」。切换设备或通道、断开连接、退出面板时自动停止。",
            "自动全屏 · ADB 高级模式",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        if(!Selected()){Tell("连接已改变，未开启自动全屏。",true);return;}
        var source=new CancellationTokenSource();
        var token=source.Token;
        dockAuto=source;dockAutoPort=target;
        Show("DockStop",true);
        Tell("正在确认安卓端的外屏请求组件…");
        try{
            string Shell(string command){
                token.ThrowIfCancellationRequested();
                using(var wire=new AdbWire(target,token,4000))return wire.Shell(command);
            }
            var session=await Task.Run(()=>new DockWindow.Automatic(Shell),token);
            if(dockAuto!=source||!Selected())return;
            Tell("本次自动全屏已开启。请在安卓桌面中打开应用。");
            while(dockAuto==source&&Selected()){
                await Task.Delay(1500,token);
                if(busy)continue;
                var message=await Task.Run(()=>session.Poll(()=>!token.IsCancellationRequested&&
                    Window.Dispatcher.Invoke(()=>dockAuto==source&&Selected()&&!busy)),token);
                if(dockAuto==source&&message!=null)Tell(message);
            }
        }catch(Exception ex){
            if(!token.IsCancellationRequested&&dockAuto==source)
                Tell("自动全屏已停止。"+(ex is InvalidOperationException?ex.Message:"请检查调试通道和安卓端的桌面组件。"),true);
        }finally{
            if(dockAuto==source)StopDockAuto();
            source.Dispose();
        }
    }
    ContextMenu DockShortcuts(Port target){
        var menu=new ContextMenu{PlacementTarget=Btn("DockDesktop"),Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom,
            FontFamily=Window.FontFamily,FontSize=14,Style=(Style)Window.Resources["DockShortcuts"]};
        MenuItem Add(string id,string label,string glyph,Action action){
            var item=new MenuItem{Header=label,Style=(Style)Window.Resources["DockAction"],
                Icon=new TextBlock{Text=glyph,FontFamily=new FontFamily("Segoe MDL2 Assets"),Foreground=Color("#285ADC")}};
            System.Windows.Automation.AutomationProperties.SetAutomationId(item,id);
            item.Click+=(s,e)=>action();
            menu.Items.Add(item);
            return item;
        }
        void Divider()=>menu.Items.Add(new Separator{Margin=new Thickness(12,2,12,2)});
        Add("DockExternal","启动外接桌面","\uE7F4",()=>LaunchDock(target,Bridge.DockEntry.External));
        Add("DockLocal","进入平板本机桌面","\uE70A",()=>LaunchDock(target,Bridge.DockEntry.Local));
        var wireless=current?.Wireless;
        var remote=Add("DockWireless","无线桌面到电脑","\uE701",()=>WirelessDock(wireless));
        remote.IsEnabled=wireless?.Ready==true&&!wireless.Emulated;
        remote.ToolTip="在此无线连接新建独立桌面并启用平板外屏控制。可从本菜单停止服务。";
        Add("PcOptions","虚拟桌面设置…","\uE713",()=>OpenDesktopOptions(target));
        Divider();
        var enable=Add("DockEnable","启用平板外屏控制（ADB）","\uE7FC",()=>ChangeDockControl(target,DockControl.Action.Start));
        enable.ToolTip="用 ADB 在所选平板启用外屏输入和显示控制。关闭电脑面板不会自动停止。";
        var disable=Add("DockDisable","停止外屏控制 / 恢复内屏","\uE71A",()=>ChangeDockControl(target,DockControl.Action.Stop));
        disable.ToolTip="停止所选平板的外屏控制服务并请求恢复平板内屏。";
        Divider();
        Add("DockMarket","应用市场","\uE719",()=>LaunchDock(target,Bridge.DockEntry.Market));
        Add("DockFiles","文件管理器","\uE8B7",()=>LaunchDock(target,Bridge.DockEntry.Files));
        Divider();
        Add("DockFullscreen","外屏应用全屏…","\uE740",()=>FullscreenExternalApp(target));
        if(dockAuto==null)Add("DockAuto","开启自动全屏…","\uE7E8",()=>StartDockAuto(target));
        else Add("DockAuto","停止自动全屏","\uE71A",()=>StopDockAuto("已停止自动全屏。"));
        return menu;
    }
    void Controls(){
        if(dockAuto!=null&&(dockAutoPort?.Same(Route)!=true||dockAutoPort.Epoch?.Alive!=true))
            StopDockAuto("设备或通道已改变，自动全屏已停止。");
        Btn("Files").IsEnabled=current?.Ready==true||SelectedApple!=null;
        Btn("Files").ToolTip=SelectedApple!=null?"浏览支持共享的苹果应用文稿 (Ctrl + E)":"浏览文件，双向拖放 (Ctrl + E)";
        Btn("SendFiles").IsEnabled=current?.Ready==true;
        DesktopButtons();
        foreach(var id in new[]{"AirAction","CableAction","Shot","Mirror","Console","FrameOptions","DockDesktop","DockMenu"})Btn(id).IsEnabled=!busy&&current?.Ready==true;
    }
    void State(string name,bool on) {
        var b=Btn(name);b.Background=on?Brushes.White:Brushes.Transparent;
        b.Foreground=Color(on?"#2559D9":"#64758C");
        b.BorderBrush=Color(on?"#D3E1FB":"#00FFFFFF");
    }
    void PaintChoice(string prefix,int value){for(int i=0;i<3;i++){var b=Btn(prefix+i);b.Background=Color(i==value?"#E7F0FF":"#FFFFFF");b.BorderBrush=Color(i==value?"#8DAFFB":"#DEE6F2");b.Foreground=Color(i==value?"#1E56DC":"#48607F");}}
    void Bar(string id,double fraction) {
        double f=Math.Max(0,Math.Min(1,fraction));
        Get<ColumnDefinition>(id+"Fill").Width=new GridLength(f,GridUnitType.Star);
        Get<ColumnDefinition>(id+"Rest").Width=new GridLength(1-f,GridUnitType.Star);
    }
    string RouteName(Port p)=>p.Emulated?"模拟器":p.Wifi?"无线":"USB";
    string DayStatus(Device d)=>d.Status=="unauthorized"||d.Status=="authorizing"?"等待授权":d.Status=="offline"?"设备离线":"等待设备";
    void DrawList() {
        var signature=AppleSignature+";"+selected+";"+string.Join("|",data.Devices.Select(x=>x.Id+x.Label+x.Info?.Tablet+x.Status+x.Wireless?.Address+x.Wired?.Address));
        if(signature==listVersion)return;
        listVersion=signature;
        var list=Get<StackPanel>("DeviceList");list.Children.Clear();
        foreach(var d in data.Devices){
            bool active=d.Id==selected;
            var button=new Button{Style=(Style)Window.Resources["Side"],Height=62,HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new Thickness(11,0,7,0),Margin=new Thickness(0,0,0,5),ToolTip=d.Label+"  ·  "+d.Id};
            if(active){button.Background=Color("#253D66");button.BorderBrush=Color("#375787");}
            var row=new DockPanel();
            var icon=new TextBlock{FontFamily=new FontFamily("Segoe MDL2 Assets"),Text=d.Info?.Glyph??"\uE8EA",FontSize=21,Foreground=Color(active?"#81B4FF":"#ADC4E8"),Margin=new Thickness(1,0,11,0),VerticalAlignment=VerticalAlignment.Center};
            row.Children.Add(icon);
            var label=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
            label.Children.Add(new TextBlock{Text=d.Info?.Model=="TB324ZC"&&d.Label.StartsWith("联想AI平板 ")?d.Label.Substring(7):d.Label,TextTrimming=TextTrimming.CharacterEllipsis,FontSize=14,FontWeight=FontWeights.SemiBold,Foreground=Brushes.White});
            var status=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,6,0,0)};
            status.Children.Add(new System.Windows.Shapes.Ellipse{Width=6,Height=6,Fill=Color(d.Ready?"#54DBAD":"#F5C666"),Margin=new Thickness(0,0,7,0)});
            status.Children.Add(new TextBlock{Text=d.Ready?(d.Wireless!=null?(d.Wired!=null?"Wi-Fi + USB":"Wi-Fi"):RouteName(d.Wired))+" · "+FileNames.Badge(d.Id):DayStatus(d),Foreground=Color("#BDD0F1"),FontSize=12});
            label.Children.Add(status);row.Children.Add(label);button.Content=row;
            string key=d.Id;
            button.Click+=(s,e)=>{selected=key;Draw();SavePrefs();};
            list.Children.Add(button);
        }
        AppendAppleRows(list);
        if(SelectedApple!=null)list.Dispatcher.BeginInvoke(new Action(()=>{
            var ix=iosList.Keys.ToList().IndexOf(selected)+data.Devices.Count;
            if(SelectedApple!=null&&ix>=0&&ix<list.Children.Count)((FrameworkElement)list.Children[ix]).BringIntoView();
        }));
        if(data.Devices.Count==0 && iosList.Count==0) list.Children.Add(new TextBlock{Text="暂无设备",Margin=new Thickness(12,4,0,0),Foreground=Color("#8FA6C9")});
    }
    void Draw() {
        var ios=SelectedApple;
        current=ios!=null?null:data.Devices.FirstOrDefault(x=>x.Id==selected)??data.Devices.FirstOrDefault();
        if(current==null&&ios==null&&iosList.Count!=0){selected=iosList.Keys.First();ios=SelectedApple;}
        if(current!=null)selected=current.Id;
        SyncCompanions(data);
        foreach(var view in browsers)view.Observe(fixedViews.Contains(view)?FindBound(view.Bound):Route,data);
        Set("Count",(data.Devices.Count+iosList.Count).ToString());
        DrawList();
        Show("LinkCard",data.WirelessLink.Length>0);
        Set("PcLink",data.WirelessLink);
        Set("PcRadio","本机 "+data.WirelessMode);
        Set("PcRates",data.WirelessInfo);
        Show("PcRates",data.WirelessInfo.Length>0);
        Set("Time",DateTime.Now.ToString("HH:mm:ss")+"  更新");
        Show("Welcome",current?.Ready!=true);Show("Details",current?.Ready==true);
        Controls();
        Show("AppleDetails",ios!=null);
        RefreshFrameSession();
        if(ios!=null){Show("Welcome",false);Show("Details",false);PaintApple(ios);return;}
        lastAppleKey=null;
        if(current?.Ready!=true){
            Set("EmptyTitle",current==null?"连接安卓设备":DayStatus(current));
            Set("EmptyHelp",current==null?"在安卓设备上开启无线调试，选择无线连接进行配对。\n也可以用 USB 数据线连接并允许调试。":
              current.Status=="unauthorized"||current.Status=="authorizing"?"请解锁安卓设备，在系统的调试授权弹窗里点「允许」。\n确认后将自动接入，无须重开面板。":"请唤醒设备并检查调试连接。若处于恢复模式，请返回安卓系统。");
            if(DateTime.UtcNow>noticeUntil)Set("Notice","自动检测已开启");
            return;
        }
        var d=current;var u=d.Wired;var w=d.Wireless;var h=d.Info;
        var r=Route;
        Set("MainName",h.Name);
        PaintAndroidFrame(r);
        Txt("MainName").ToolTip=h.Name;
        Set("RadioTitle",r.Wifi?"无线链路":"连接通道");
        Set("RadioValue",r.Emulated?"模拟器":r.Wifi?h.Radio:"USB");
        string rate=h.TxMbps>0&&h.RxMbps>0?"↑ "+h.TxMbps+"   ↓ "+h.RxMbps+" Mbps":h.Band;
        Set("RadioDetail",r.Emulated?"本机环境":!r.Wifi?"数据线直连":rate==""?"无线调试":rate);
        Txt("RadioDetail").ToolTip="设备上报的收发链路速率，实际速度请查看传输中心";
        Txt("MainName").FontSize=h.Name.Length>19?21:25;
        Set("LinkName",RouteName(r)+"已连接");
        Set("HeroIcon",r.Emulated?"\uE7F4":r.Wifi?"\uE701":"\uE88E");
        if((Get<Canvas>("TabletArt").Visibility==Visibility.Visible)!=h.Tablet&&SystemParameters.ClientAreaAnimation){
            var art=Get<Canvas>(h.Tablet?"TabletArt":"PhoneArt");
            art.BeginAnimation(UIElement.OpacityProperty,new System.Windows.Media.Animation.DoubleAnimation(.4,1,TimeSpan.FromMilliseconds(200)));
        }
        Show("PhoneArt",!h.Tablet);Show("TabletArt",h.Tablet);
        Set("CableIcon",r.Emulated?"\uE7F4":"\uE88E");
        Set("CableTitle",r.Emulated?"模拟器通道":"USB 调试");
        Btn("CableAction").Visibility=r.Emulated?Visibility.Collapsed:Visibility.Visible;
        Show("PreferenceBox",!r.Emulated);
        Btn("AirAction").Visibility=r.Emulated?Visibility.Collapsed:Visibility.Visible;
        Set("ModelTag",(h.Tablet?"平板":"手机")+"   /   "+h.Model);
        Set("SystemInfo","Android "+h.Android+"    ·    API "+h.Api+"    ·    "+h.Maker);
        Set("BatteryIcon",h.Charge==2?"\uE83E":"\uE850");
        Set("Battery",h.Level<0?"—":h.Level+"%");
        Set("Charge",h.Charge==2?"充电中":h.Charge==5?"已充满":"");
        Bar("Battery",h.Level/100.0);
        Set("Storage",h.Total<1?"—":h.Used.ToString("0.#")+" / "+h.Total.ToString("0.#")+" GiB");
        Txt("Storage").ToolTip=h.Total<1?"暂未读到存储容量":"已用 / 总容量，剩余 "+Math.Max(0,h.Total-h.Used).ToString("0.#")+" GiB";
        Bar("Storage",h.Total==0?0:h.Used/h.Total);
        Set("Display",h.Size);Set("Density",h.Dpi==""?h.Model:h.Dpi+" dpi");
        State("PreferUSB",preferUSB);State("PreferWifi",!preferUSB);
        var usbHint=w==null&&u!=null&&!u.Emulated?Bridge.UsbHint(u.Info):"";
        var air=w==null?Bridge.UsbEndpoint(u):data.Services.FirstOrDefault(x=>!x.Pair&&w.Address.StartsWith(x.Name+"."))?.Address;
        if(air==null&&w!=null)air=w.Address.Contains("._adb-tls-connect.")?(h.Ip.Length>0?h.Ip+" · 已验证":"无线通道已验证"):w.Address;
        Set("AirAddr",r.Emulated?"模拟器独立连接":air??(h.Ip.Length>0?h.Ip:"未读到 Wi-Fi 地址"));
        Set("CableAddr",u?.Address??"可随时接入数据线");
        Set("AirState",r.Emulated?"不适用":w!=null?(r==w?"使用中":"已连接"):
            h.SameLan==false?"网段不同":h.DebugStateKnown&&!h.Wireless?"调试已关":"未连接");
        Set("CableState",u==null?"未连接":r==u?"使用中":"已授权");
        Txt("AirState").Foreground=Color(w==null?"#7889A1":"#087F68");
        Txt("CableState").Foreground=Color(u==null?"#7889A1":"#087F68");
        Set("AirActionText",w!=null?"断开无线":u!=null&&h.Api>=30&&!u.Emulated?(h.Wireless?"连接无线":"开启无线"):"无线连接");
        Set("CableActionText",u==null?"接入方法":r==u?"连接说明":"切换 USB");
        if(DateTime.UtcNow>noticeUntil){
            Set("Notice",usbHint.Length>0?usbHint:data.Devices.Any(x=>!x.Ready)?"有设备等待确认，请查看左侧设备列表":r.Wifi?(u==null?"无线传输已就绪 · 无需连接数据线":"无线调试已就绪，可以拔掉数据线"):"已选择 "+RouteName(r)+" 连接");
            Txt("Notice").Foreground=Color("#60718A");
        }
    }

    readonly Dictionary<string,Process> mirrors=new Dictionary<string,Process>();
    bool neural, basicKeys;
    void Mirror(bool otg=false,bool forceHid=false,int mode=0,Port pinned=null) {
        var p=pinned??(otg||mode==8?current?.Wired:mode==7?current?.Wireless:Route);
        if(p==null){if(mode==7)Pane(0);else Tell("当前通道不可用，请检查设备连接",true);return;}
        if(mirrors.TryGetValue(p.Key,out var running)&&!running.HasExited){
            RevealMirror(running);
            Tell("该设备已在投屏。可在「投屏外观」中直接切换机身和比例。");return;
        }
        if(!File.Exists(Bridge.Scrcpy)){
            Tell("缺少投屏工具，请在工具目录中补齐 Screen control miracast 文件夹。",true);return;
        }
        var child=Bridge.Mirror(p,quality,audio,hid||forceHid,otg,neural,basicKeys,otg?null:AndroidFrameFile(p));
        mirrors[p.Key]=child;
        child.Exited+=(s,e)=>Window.Dispatcher.BeginInvoke(new Action(()=>{
            if(mirrors.TryGetValue(p.Key,out var old)&&old==child){
                mirrors.Remove(p.Key);
                RefreshFrameSession();
                Tell(child.ExitCode==0?"投屏已结束":"投屏中断，请确认连接或关闭外设直通后重试",child.ExitCode!=0);
            }
            child.Dispose();
        }));
        child.EnableRaisingEvents=true;
        Tell(otg?"正在启动 OTG 直通":"正在通过 "+RouteName(p)+" 启动投屏…");
    }
    static void RevealMirror(Process player){
        if(player==null||player.HasExited)return;
        var handle=player.MainWindowHandle;
        if(handle==IntPtr.Zero)return;
        if(IsIconic(handle))ShowWindow(handle,9);
        FocusWindow(handle);
    }
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h,int c);
    [DllImport("user32.dll",EntryPoint="SetForegroundWindow")] static extern bool FocusWindow(IntPtr h);
    void Pane(int type){
        if(pairBusy)return;
        Close();Show("Shade",true);
        Get<Grid>("Details").IsEnabled=false;Get<Grid>("Welcome").IsEnabled=false;
        Set("PaneTitle",new[]{"无线连接","投屏设置","USB 接入","跨端协同","桌面悬浮球与剪贴板","添加苹果设备","投屏外观","iPhone 与 iPad 驱动","虚拟桌面设置"}[type]);
        Show("WirelessPane",type==0);Show("SettingsPane",type==1);Show("UsbPane",type==2);Show("AccessPane",type==3);
        Show("CompanionPane",type==4);Show("ApplePane",type==5);
        Show("FramePane",type==6);Show("DriverPane",type==7);Show("PcPane",type==8);
        if(type==7)RefreshCable();
        if(type==6)PrepareAndroidFrame();
        if(type==4)RenderCompanions();
        if(type==5)OpenApple();
        if(type==3)PrepareAccess();
        if(type==0)Switch(0);
        if(type==1){
            Show("FrameSettingsRow",Route?.Ready==true);
            Get<CheckBox>("AutoUpdates").IsChecked=autoUpdates;
            Get<CheckBox>("Neural").IsChecked=neural;
            Get<CheckBox>("BasicKeys").IsChecked=basicKeys;
            Set("NeuralHelp",ImeRelay.NeuralReady?"对安卓和苹果投屏画面做本机神经渲染。可能改变文字细节并增加延迟，重开投屏生效。":"点击「一键安装」获取增强组件。安装期间仍可使用原画投屏。");
            draft=quality;PaintChoice("Quality",draft);
            Get<CheckBox>("Audio").IsChecked=audio;Get<CheckBox>("Hid").IsChecked=hid;
            Btn("Otg").IsEnabled=current?.Wired!=null&&!current.Wired.Emulated;
        }
        Btn("ClosePane").Focus();
    }
    void Close(){
        if(pairBusy)return;
        HideInvite();Show("Shade",false);qrName=qrPassword="";waiting=null;
        desktopTarget=null;
        frameFromSettings=false;frameDraft=null;framePreview=null;frameTarget=null;
        PaintFrameArt("Draft",null);
        Get<Image>("QR").Source=null;
        Get<PasswordBox>("Pin").Clear();Get<TextBox>("Address").Clear();
        Get<Grid>("Details").IsEnabled=true;Get<Grid>("Welcome").IsEnabled=true;
    }
    void Switch(int j){
        if(pairBusy)return;
        if(j!=2)waiting=null;
        lastHint=null;
        qrName=qrPassword="";Get<Image>("QR").Source=null;
        Get<PasswordBox>("Pin").Clear();Get<TextBox>("Address").Clear();lastFill="";
        tab=j;PaintChoice("Tab",j);Show("QRPane",j==0);Show("Codes",j!=0);Show("PinRow",j==1);
        Set("CodeHint",j==1?"在手机「无线调试」里选择「使用配对码配对设备」。输入弹窗中的地址和六位码。已配对请选「直接连接」。":"在手机「无线调试」主页查看当前地址。换网或重新开启后，连接端口可能改变。请勿使用配对弹窗里的端口。");
        Set("AddressLabel",j==1?"IP 地址和配对端口":"IP 地址和连接端口");
        Set("SendCodeText",j==1?"配对并连接":"连接设备");
        Set("PairStatus",j==1?"没有自动填入地址时，请手动填写弹窗里的 IP 和配对端口。配对码不会保存。":"核对目标设备，再填写无线调试主页上的地址和连接端口。");
        serviceStamp=null;
        if(j==0)MakeQR();else UpdatePair();
    }
    void MakeQR(){
        qrName="studio-"+RandomId(8);qrPassword=RandomId(8);
        expires=DateTime.UtcNow.AddMinutes(3);
        using(var g=new QRCodeGenerator())
        using(var q=g.CreateQrCode("WIFI:T:ADB;S:"+qrName+";P:"+qrPassword+";;",QRCodeGenerator.ECCLevel.M))
        using(var png=new PngByteQRCode(q))
        using(var mem=new MemoryStream(png.GetGraphic(7,true))){
            var img=new BitmapImage();img.BeginInit();img.CacheOption=BitmapCacheOption.OnLoad;img.StreamSource=mem;img.EndInit();img.Freeze();
            Get<Image>("QR").Source=img;
        }
        Set("PairStatus","等待手机扫码 · 两端请连同一局域网。二维码 3 分钟内有效。");
    }
    async void ResolveQr(string name){
        if(resolvingQr)return;
        resolvingQr=true;
        try{
            var result=await Task.Run(()=>AdbDiscovery.Resolve(name,true));
            if(result!=null&&Window.IsVisible&&Pairing&&tab==0&&!pairBusy&&qrName==name&&DateTime.UtcNow<expires)
                DoConnect(result.Address,qrPassword);
        }finally{resolvingQr=false;}
    }
    void UpdatePair(){
        if(!Pairing||pairBusy)return;
        if(tab==0){
            if(qrName.Length==0)return;
            if(DateTime.UtcNow>=expires){qrName=qrPassword="";Get<Image>("QR").Source=null;Set("PairStatus","二维码已过期，点击上方按钮重新生成。");return;}
            var d=data.Services.FirstOrDefault(x=>x.Pair&&x.Name==qrName);
            if(d!=null){DoConnect(d.Address,qrPassword);return;}
            int seconds=(int)Math.Ceiling((expires-DateTime.UtcNow).TotalSeconds);
            if(seconds<=175)ResolveQr(qrName);
            if(seconds<=168)Set("PairStatus","尚未收到配对请求 · 剩余 "+seconds+" 秒\n已扫码？两端改选「配对码」，输入手机弹窗里的地址、配对端口和六位码。");
            return;
        }
        if(waiting!=null){
            var links=data.Devices.SelectMany(x=>x.Links);
            var ready=waiting.Online(links);
            if(ready!=null){FinishWireless(ready,true);return;}
            var usb=links.FirstOrDefault(p=>!p.Wifi&&waiting.Matches(p));
            var hint=usb==null?waiting.Message:"已配对，尚未连接。"+Bridge.UsbHint(usb.Info);
            if(Txt("PairStatus").Text==lastHint||lastHint==null)Set("PairStatus",lastHint=hint);
        }
        var found=data.Services.Where(x=>x.Pair==(tab==1)&&!x.Name.StartsWith("studio-")&&
            (waiting==null||waiting.Service(x.Name))).ToArray();
        string stamp=string.Join("|",found.Select(x=>x.Address));
        if(stamp==serviceStamp)return;
        serviceStamp=stamp;
        var target=Get<TextBox>("Address");
        if(target.Text==""||target.Text==lastFill){
            lastFill=tab==1&&found.Length==1?found[0].Address:"";target.Text=lastFill;
        }
        var area=Get<StackPanel>("Found");area.Children.Clear();
        foreach(var d in found){
            var addr=d.Address;
            var b=new Button{Content="选择   "+addr+"    ·    "+d.Name.Short(22),Style=(Style)Window.Resources["Link"],HorizontalAlignment=HorizontalAlignment.Left};
            b.Click+=(s,e)=>{target.Text=addr;lastFill=addr;};
            area.Children.Add(b);
        }
    }
    void Submit(){
        var pin=Get<PasswordBox>("Pin").Password;
        if(tab==1&&!Regex.IsMatch(pin,@"^[0-9]{6}$")){Set("PairStatus","请输入设备上显示的六位配对码");return;}
        try{var a=Bridge.Endpoint(Get<TextBox>("Address").Text);DoConnect(a,tab==1?pin:null);}
        catch(Exception ex){Set("PairStatus",ex.Message);}
    }
    async void DoConnect(string addr,string pass){
        if(pairBusy)return;
        pairBusy=true;
        qrName=qrPassword="";Get<Image>("QR").Source=null;Get<PasswordBox>("Pin").Clear();
        Set("PairStatus",pass!=null?"正在配对，请保持无线调试页面打开…":"正在连接设备…");
        Btn("ClosePane").IsEnabled=false;Get<StackPanel>("WirelessPane").IsEnabled=false;
        Port connected=null;
        var pendingPair=waiting;
        try{
            connected=await Task.Run(()=>Bridge.Connect(addr,pass,pendingPair));
        }catch(PairedOffline ex){
            ShowPairedOffline(ex);
        }catch(Exception ex){Set("PairStatus",ex.GetBaseException().Message+(tab==0?"。可更换二维码或改用「配对码」。":""));}
        finally{
            Btn("ClosePane").IsEnabled=true;Get<StackPanel>("WirelessPane").IsEnabled=true;pairBusy=false;
            if(connected!=null)FinishWireless(connected,pass!=null||pendingPair!=null);
            Refresh(true);
        }
    }
    string lastHint;
    void FinishWireless(Port connected,bool paired){
        // Keep open file browsers pinned to their original device and channel.
        var switchDevice=!browsers.Any(b=>b.Active||b.Running);
        if(switchDevice){selected=connected.Key;preferUSB=false;SavePrefs();}
        Close();
        if(switchDevice&&data.Devices.Any(x=>x.Id==selected))Draw();
        Tell((paired?"已配对并连接  ":"已无线连接  ")+connected.Info.Name+(switchDevice?"":" · 保留当前文件管理连接"));
    }
    internal void ShowPairedOffline(PairedOffline reason){
        pairBusy=false;
        waiting=reason;
        Switch(2);
    }
}
}
