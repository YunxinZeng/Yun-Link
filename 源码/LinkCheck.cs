// Local verification only. Deliberately not part of the Windows application.
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Threading;
namespace DroidDesk {
internal partial class Desk {
    [DllImport("iPhoneMirror.Core.dll",CharSet=CharSet.Unicode,ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
    static extern int im_external_session_create(string name,ref AppleCore.Options opts,out ulong session);
    [DllImport("iPhoneMirror.Core.dll",CallingConvention=CallingConvention.Cdecl)]
    static extern int im_external_session_push(ulong session,uint kind,uint width,uint height,byte[] data,uint length);
    static void Assert(bool yes,string name){
        if(!yes)throw new InvalidOperationException(name);
        Console.WriteLine("PASS "+name);
    }
    internal static void CaptureUI(FrameworkElement element,string path,bool control=false){
        element.UpdateLayout();
        var frame=new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth),(int)Math.Ceiling(element.ActualHeight),96,96,PixelFormats.Pbgra32);
        var picture=new DrawingVisual();
        using(var dc=picture.RenderOpen()){
            var box=new Rect(0,0,element.ActualWidth,element.ActualHeight);
            var brush=new VisualBrush(element){Stretch=Stretch.Fill};
            if(control)dc.DrawRectangle(Brushes.White,null,box);
            else{brush.ViewboxUnits=BrushMappingMode.Absolute;brush.Viewbox=box;}
            dc.DrawRectangle(brush,null,box);
        }
        frame.Render(picture);
        var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(frame));using(var f=File.Create(path))enc.Save(f);
    }
    // Capture the device controls without addresses, user-assigned names or serials.
    // The default check must not send a launch request to an attached Android device.
    internal async Task VerifyDockLayout(string dir){
        timer.Stop();appleTick.Stop();
        while(refreshingApple||polling)await Task.Delay(100);
        timer.Stop();appleTick.Stop();
        if(LinkCheck.OfflineDock){
            Console.WriteLine("Offline WPF preview with sample device data, no ADB connection");
            var tablet=new Info{Serial="sample",Model="TB324ZC",Tablet=true,Name="Android 平板",Android="17",
                Maker="LENOVO",Api=37,Size="2560 × 1600",Dpi="360",Ip="",Level=85,WifiStandard=8};
            var example=new Port{Status="device",Wifi=true,Address="demo",Info=tablet};
            data.Devices.Add(new Device{Id=tablet.Serial,Links=new System.Collections.Generic.List<Port>{example}});
        }
        var device=data.Devices.Single(d=>d.Ready&&d.Info.Model=="TB324ZC");
        selected=device.Id;Draw();
        var header=(DockPanel)((StackPanel)Btn("Console").Parent).Parent;
        var button=Btn("DockDesktop");
        var expand=Btn("DockMenu");
        var details=Get<Grid>("Details");
        Console.WriteLine("WPF scale "+VisualTreeHelper.GetDpi(details).DpiScaleX);
        // Only the Android details card is recorded, with private fields obscured.
        Set("MainName","设备名已隐藏");
        Set("AirAddr","地址已隐藏");
        Set("CableAddr","标识已隐藏");
        Set("Storage","已隐藏");
        Bar("Storage",0);
        Assert(button.ToolTip.ToString().Contains("HDMI")&&button.ToolTip.ToString().Contains("ADB"),"dock requirements visible");
        var version=System.Diagnostics.FileVersionInfo.GetVersionInfo(typeof(Desk).Assembly.Location).ProductVersion;
        Assert(Window.Title=="Yun Link  ·  "+version&&version==ProductInfo.Version&&
               typeof(Desk).Assembly.GetName().Version.ToString(3)==ProductInfo.NumericVersion,"dock build identity");
        foreach(int width in new[]{1100,980}){
            Window.Width=width;Window.Height=width==980?670:759;
            await Task.Delay(150);Window.UpdateLayout();
            Assert(header.IsVisible&&Route.Same(device.Route(preferUSB)),"device connection controls on selected tablet");
            var origin=button.TranslatePoint(new Point(),header);
            var console=Btn("Console").TranslatePoint(new Point(),header);
            var arrow=expand.TranslatePoint(new Point(),header);
            Assert(button.IsVisible&&button.IsEnabled&&console.X>85&&console.X+Btn("Console").ActualWidth<=origin.X+.1&&
                   button.ActualHeight<=header.ActualHeight,"dock shortcut fits without covering the title or ADB terminal");
            Assert(expand.IsVisible&&expand.IsEnabled&&arrow.X>=origin.X+button.ActualWidth-.1&&
                   arrow.X+expand.ActualWidth<=header.ActualWidth+.1,"dock menu fits beside desktop shortcut");
            CaptureUI(header,Path.Combine(dir,"dock-"+width+".png"),true);
            CaptureUI(details,Path.Combine(dir,"device-"+width+".png"),true);
        }
        MenuItem ActionById(ContextMenu m,string id)=>m.Items.OfType<MenuItem>().Single(
            item=>System.Windows.Automation.AutomationProperties.GetAutomationId(item)==id);
        if(LinkCheck.OfflineDock){
            var sample=device.Wireless;
            sample.Wifi=false;Controls();
            var usb=DockShortcuts(Route);
            Assert(!ActionById(usb,"DockWireless").IsEnabled&&!Btn("WirelessDesktopButton").IsEnabled&&
                Btn("UsbDesktopButton").IsEnabled&&Btn("UsbDesktopOptions").IsEnabled&&
                ActionById(usb,"DockExternal").IsEnabled&&ActionById(usb,"DockFullscreen").IsEnabled&&
                ActionById(usb,"DockEnable").IsEnabled&&ActionById(usb,"DockDisable").IsEnabled,
                "USB only disables wireless desktop, preserving physical display commands");
            sample.Wifi=true;Controls();
        }
        var menu=DockShortcuts(Route);
        Assert(menu.PlacementTarget==button&&menu.Items.OfType<MenuItem>().Count()==10&&
            ActionById(menu,"DockExternal").Header.ToString()=="启动外接桌面"&&
            ActionById(menu,"DockLocal").Header.ToString()=="进入平板本机桌面","external and local desktop choices");
        Assert(ActionById(menu,"DockMarket").Header.ToString()=="应用市场"&&
            ActionById(menu,"DockFiles").Header.ToString()=="文件管理器","dock menu exposes market and file manager");
        Assert(ActionById(menu,"DockFullscreen").Header.ToString().Contains("外屏应用全屏"),"external app confirmation entry");
        var startControl=ActionById(menu,"DockEnable");
        var stopControl=ActionById(menu,"DockDisable");
        Assert(startControl.IsEnabled&&stopControl.IsEnabled&&
            startControl.Header.ToString()=="启用平板外屏控制（ADB）"&&stopControl.Header.ToString()=="停止外屏控制 / 恢复内屏",
            "explicit ADB controls use distinct menu actions");
        Assert(ActionById(menu,"DockAuto").Header.ToString()=="开启自动全屏…"&&!Btn("DockStop").IsVisible,"automatic fullscreen starts off");
        Assert(ActionById(menu,"DockWireless").Header.ToString()=="无线桌面到电脑"&&
            ActionById(menu,"DockWireless").IsEnabled&&Btn("WirelessDesktopButton").IsEnabled,
            "wireless desktop button and menu available on wireless route");
        Assert(ActionById(menu,"PcOptions").Header.ToString()=="虚拟桌面设置…"&&
            Btn("WirelessDesktopOptions").IsEnabled,"virtual desktop settings available on active link");
        Btn("WirelessDesktopOptions").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(150);
        var pcPanel=Get<DockPanel>("PcPane");
        var card=(FrameworkElement)((FrameworkElement)pcPanel.Parent).Parent;
        Assert(pcPanel.IsVisible&&Btn("PcLaunch").IsEnabled&&Get<RadioButton>("PcFlex").IsChecked==true,
            "desktop pane opens with a flexible 1920x1080 desktop");
        Assert(card.ActualHeight<=Window.ActualHeight-31&&Btn("PcLaunch").TranslatePoint(new Point(),card).Y+Btn("PcLaunch").ActualHeight<=card.ActualHeight,
            "desktop action buttons visible at narrow width");
        CaptureUI(card,Path.Combine(dir,"desktop-default.png"),true);
        Btn("PcUltra").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(ReadDesktop().Spec=="2520x1080/160","21:9 resolution preset");
        Btn("PcSwap").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(ReadDesktop().Size=="1080x2520","virtual desktop portrait swap");
        Get<TextBox>("PcWidth").Text="1024";Get<TextBox>("PcHeight").Text="1536";Get<TextBox>("PcDpi").Text="240";
        Get<RadioButton>("PcFixed").IsChecked=true;
        Window.UpdateLayout();
        Assert(ReadDesktop().ToString()=="1024x1536/240/fixed"&&Txt("PcAspect").Text.Contains("2 : 3"),
            "custom dimensions, DPI, fixed mode and ratio preview agree");
        CaptureUI(card,Path.Combine(dir,"desktop-custom.png"),true);
        Get<TextBox>("PcHeight").Text="0";
        Assert(!Btn("PcLaunch").IsEnabled&&!Btn("PcSave").IsEnabled,"invalid resolution prevents launch and save");
        Btn("PcDefault").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Window.UpdateLayout();
        Assert(Btn("PcLaunch").IsEnabled&&ReadDesktop().ToString()==DesktopSize.Default.ToString(),"desktop reset restores launch");
        Btn("ClosePane").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Window.UpdateLayout();
        Assert(!Open&&!pcPanel.IsVisible&&desktopTarget==null,"close desktop draft without creating a session");
        menu.IsOpen=true;
        try{
            await Task.Delay(220);
            Assert(menu.IsOpen&&menu.ActualWidth>=210&&menu.ActualHeight>120,"dock menu rendered");
            CaptureUI(menu,Path.Combine(dir,"dock-menu.png"),true);
            Assert(startControl.IsVisible&&stopControl.IsVisible&&
                startControl.TranslatePoint(new Point(),menu).Y+startControl.ActualHeight<=stopControl.TranslatePoint(new Point(),menu).Y+.1&&
                stopControl.TranslatePoint(new Point(),menu).Y+stopControl.ActualHeight<=menu.ActualHeight,
                "start and restore options fit the menu");
            var guide=(TextBlock)menu.Template.FindName("DockGuide",menu);
            Assert(guide.IsVisible&&guide.Text.Contains("触控板")&&guide.Text.Contains("Xbox")&&
                guide.Text.Contains("多显示器")&&guide.Text.Contains("主机模式")&&guide.Text.Contains("实体键鼠或手柄")&&
                guide.Text.Contains("Ctrl + Alt + Q")&&guide.Text.Contains("停止"),"visible tablet control and hardware guidance");
            var location=guide.TranslatePoint(new Point(),menu);
            Assert(guide.ActualHeight<=guide.LineHeight*4+2&&location.Y+guide.ActualHeight<=menu.ActualHeight&&
                location.X+guide.ActualWidth<=menu.ActualWidth,"guide fits narrow desktop menu");
        }finally{menu.IsOpen=false;}
        // Simulate the session lifetime, without polling the attached device.
        using(var session=new System.Threading.CancellationTokenSource()){
            dockAuto=session;dockAutoPort=Route;Show("DockStop",true);Window.UpdateLayout();
            var stop=Btn("DockStop");
            Assert(stop.IsVisible&&stop.IsEnabled&&stop.TranslatePoint(new Point(),header).X>85&&
                ActionById(DockShortcuts(Route),"DockAuto").Header.ToString()=="停止自动全屏","visible stop action fits narrow header");
            CaptureUI(header,Path.Combine(dir,"dock-stop.png"),true);
            stop.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(session.IsCancellationRequested&&dockAuto==null&&!stop.IsVisible,"immediate manual cancellation");
        }
        busy=true;Controls();
        Assert(!button.IsEnabled&&!expand.IsEnabled,"dock disabled while busy");
        using(var session=new System.Threading.CancellationTokenSource()){
            dockAuto=session;dockAutoPort=Route;
            busy=false;current=null;Controls();
            Assert(session.IsCancellationRequested&&dockAuto==null,"ending the selected route cancels the session");
        }
        Assert(!button.IsEnabled&&!expand.IsEnabled,"dock disabled without a selected Android device");
        ActionById(menu,"DockExternal").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert(!busy&&Txt("Notice").Text.Contains("设备已改变"),"stale menu cannot send requests after the selected device disappears");
        ActionById(menu,"PcOptions").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert(!Open&&desktopTarget==null,"stale menu cannot edit another device profile");
        foreach(var item in new[]{startControl,stopControl}){
            Tell("test");
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert(!busy&&Txt("Notice").Text.Contains("设备已改变"),"stale menu cannot start or stop the external control helper");
        }
        current=device;Controls();
        Assert(button.IsEnabled&&expand.IsEnabled,"dock available on reconnect");
    }
    // Opt-in desktop integration check. GUI automation uses the production
    // buttons, the same USB/WLAN route, player and validated control service.
    internal async Task VerifyDesktopSession(string dir,string transport,string marker,bool flex,bool airplay){
        timer.Stop();appleTick.Stop();
        if(marker!=null&&File.Exists(marker))throw new ArgumentException("Choose a new stop marker");
        if(string.IsNullOrWhiteSpace(transport))throw new ArgumentException("A specific ADB transport is required");
        data=await Task.Run(()=>Bridge.Scan(true));
        var device=data.Devices.Single(d=>d.Ready&&d.Links.Any(p=>p.Ready&&p.Transport==transport&&
            (p.Emulated||p.Info.Model=="TB324ZC")));
        var port=device.Links.Single(p=>p.Ready&&p.Transport==transport);
        selected=device.Id;preferUSB=!port.Wifi;audio=false;Draw();
        Assert(port.Same(Route),"selected exact test device and transport");
        var prefix=port.Wifi?"Wireless":"Usb";
        var profilePath=DesktopFile(port);
        if(File.Exists(profilePath))throw new IOException("Profile already exists");
        void Click(string name){
            Window.UpdateLayout();
            var button=Btn(name);
            Assert(button.IsVisible&&button.IsEnabled,"enabled device action "+name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        void SetPixels(int w,int h){
            Get<TextBox>("PcWidth").Text=w.ToString();Get<TextBox>("PcHeight").Text=h.ToString();
        }
        void CaptureSettings(string name){
            Window.UpdateLayout();
            CaptureUI((FrameworkElement)((FrameworkElement)Get<DockPanel>("PcPane").Parent).Parent,
                Path.Combine(dir,name+".png"),true);
        }
        WirelessDesktop session=null;
        try{
            Click(prefix+"DesktopOptions");
            SetPixels(1440,900);
            Get<TextBox>("PcDpi").Text="160";
            Get<RadioButton>(flex?"PcFlex":"PcFixed").IsChecked=true;
            CaptureSettings("desktop-launch");
            Click("PcSave");
            Assert(!Open&&SavedDesktop(port).ToString()==(flex?"1440x900/160":"1440x900/160/fixed"),"saved custom dimensions in isolated QA profile");
            Click(prefix+"DesktopButton");
            for(int i=0;i<700&&busy;i++)await Task.Delay(100);
            if(busy||!pcDesktops.TryGetValue(port.Key,out session))throw new IOException(Txt("Notice").Text);
            Assert(session.Running&&session.DisplayId>0&&session.Initial.Flex==flex,"new independent virtual display starts in selected mode");
            Console.WriteLine("display="+session.DisplayId+" player="+session.Window.Id+" initial="+session.Initial.Spec);
            if(!session.ControlReady)throw new IOException(session.ControlNotice);
            Assert(session.ControlReady,"same-session external controller ready");
            await Task.Delay(1000);
            var before=await Task.Run(()=>session.ReadSize());
            Console.WriteLine("Before "+before);
            Assert(!string.IsNullOrEmpty(before),"read original size from this session");
            int w=before=="1280x720"?1120:1280,h=before=="1280x720"?800:720;
            Click(prefix+"DesktopOptions");
            SetPixels(w,h);
            CaptureSettings("desktop-resize");
            Click("PcLaunch");
            if(Open)throw new IOException(Txt("PcHint").Text);
            string after="";
            for(int n=0;n<14;n++){
                await Task.Delay(450);
                after=await Task.Run(()=>session.ReadSize());
                if(flex?after==w+"x"+h:n>=3)break;
            }
            Console.WriteLine("After "+after);
            string window=session.ClientSize();
            Console.WriteLine("Window "+window);
            Assert(window==w+"x"+h,"scrcpy window client area has the requested size");
            if(flex)Assert(session.Running&&after!=before&&after==w+"x"+h,"Android screen follows the actual desktop window");
            else Assert(session.Running&&after==before,"fixed Android resolution survives independent viewport resize");
            if(airplay){
                Click("Apple");
                Assert(apple!=null&&!apple.Air,"Apple core available in the same desktop");
                try{
                    Click("AirToggle");
                    for(int n=0;n<60&&apple.Air&&!Txt("AirPlayStatus").Text.StartsWith("接收名称");n++)
                        await Task.Delay(250);
                    Assert(apple.Air&&apple.Ready(out _)&&Txt("AirPlayStatus").Text.Contains(receiverName)&&
                        !Get<ComboBox>("AppleQuality").IsEnabled,"AirPlay receiver ready with Android desktop open");
                    Assert(session.Running&&await Task.Run(()=>session.ReadSize())==after,"Android resolution unchanged during AirPlay");
                    var panel=(FrameworkElement)((FrameworkElement)Get<ScrollViewer>("ApplePane").Parent).Parent;
                    CaptureUI(panel,Path.Combine(dir,"airplay.png"),true);
                    Click("AirToggle");
                    Assert(!apple.Air&&Get<ComboBox>("AppleQuality").IsEnabled&&session.Running,
                        "stopping AirPlay leaves the Android desktop running");
                }finally{
                    if(apple.Air)apple.Stop();
                    Close();
                }
            }
            Click(prefix+"DesktopButton");
            Assert(ReferenceEquals(session,RunningDesktop(port))&&pcDesktops.Count==1,"repeat click focuses the original session");
            Console.Out.Flush();
            if(marker!=null)while(session==RunningDesktop(port)&&!File.Exists(marker))await Task.Delay(400);
            if(session==RunningDesktop(port))await Task.Run(()=>session.Close());
            for(int n=0;n<55&&pcDesktops.ContainsKey(port.Key);n++)await Task.Delay(100);
            Assert(!pcDesktops.ContainsKey(port.Key)&&Btn(prefix+"DesktopButton").IsEnabled,
                "window closes and the ordinary button returns to launch state");
        }finally{
            if(session!=null&&pcDesktops.ContainsKey(port.Key))session.Close();
            if(File.Exists(profilePath))File.Delete(profilePath);
        }
    }
    internal async Task VerifyComponents(string dir){
        timer.Stop();appleTick.Stop();
        Window.Width=980;Window.Height=670;
        await Task.Delay(300);
        void Click(string name){
            Window.UpdateLayout();
            var button=Btn(name);
            Assert(button.IsVisible&&button.IsEnabled,"available "+name);
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        }
        void Shot(string name)=>CaptureUI((FrameworkElement)Window.Content,Path.Combine(dir,name+".png"));
        Click("Options");Click("SettingsDrivers");
        for(int i=0;checkingCable&&i<160;i++)await Task.Delay(250);
        Shot("drivers");
        Assert(!checkingCable&&!installingCable,"read-only USB discovery finished");
        Console.WriteLine("USB devices "+CableBox.Items.Count+" "+Txt("CableStatus").Text);
        if(Cable!=null){
            Click("CheckKeyboard");
            for(int i=0;checkingCable&&i<160;i++)await Task.Delay(250);
            Console.WriteLine(Txt("KeyboardStatus").Text);
            Shot("permission");
        }
        Assert(Cable!=null&&iosList.Values.Any(d=>!d.Wireless&&d.IsPad&&UsbSetup.Key(d.Id)==Cable.Key),"only run device test on selected iPad");
        Assert(keyboardVerified==null&&Btn("GetAppleExtras").Content.ToString()!="键鼠已验证","disk presence does not imply a device handshake");
        Click("GetAppleExtras");
        Assert(keyboardJob!=null&&componentJob==null,"keyboard button only prepares DDI");
        for(int i=0;keyboardJob!=null&&i<7200;i++)await Task.Delay(250);
        Shot("keyboard");
        Assert(ComponentInstall.HasDisk&&keyboardVerified==Cable.Key&&Btn("GetAppleExtras").Content.ToString()=="键鼠已验证","verified actual selected iPad touch and keyboard endpoints");
        Console.WriteLine("PASS device verified, no remote input sent");
        Close();await Task.Delay(90);
        Click("GetExtras");
        Assert(componentJob!=null&&keyboardJob==null,"NR button only installs model");
        for(int i=0;componentJob!=null&&i<7200;i++)await Task.Delay(250);
        Assert(componentJob==null&&ComponentInstall.HasDisk&&ImeRelay.NeuralReady,"both components ready");
        Assert(Btn("GetExtras").Content.ToString()=="已安装","installed state");
        Pane(1);Shot("installed");
        Console.WriteLine("PASS "+Txt("NeuralInstallInfo").Text);
    }
    internal async Task VerifyFrameRecovery(string dir){
        // Isolated QA tree: the test runner stages the artwork next to Frames.
        var pending=Path.Combine(AppleCore.Folder,"Frames.pending");
        var frames=Path.Combine(AppleCore.Folder,"Frames");
        Assert(Directory.Exists(pending)&&!Directory.Exists(frames),"isolated artwork staging");
        timer.Stop();appleTick.Stop();
        while(refreshingApple||polling)await Task.Delay(100);
        Assert(AndroidFrame.Phones.Length==0,"Android overview before artwork installation");
        var mock=new AppleCore.DeviceInfo{Udid="qa-recover-frame",Name="iPhone",Product="iPhone18,1",OS="27"};
        UpdateApple(new[]{mock},true);
        var phone=iosList.Values.Single(x=>x.Wireless);
        var file=ApplePref(phone);
        if(File.Exists(file))throw new IOException("Use an empty QA profile");
        Directory.CreateDirectory(Bridge.Wifi);
        var saved=new[]{"1","iphone-17-pro","deep-blue"};
        File.WriteAllLines(file,saved);
        try{
            paired=new[]{new ApplePeer{name="iPhone",productType=mock.Product,udid="11111111-2222222222222222"}};
            data.Devices.Clear();selected=phone.Key;Draw();
            var models=Get<ComboBox>("IosModels");var colors=Get<ComboBox>("IosColors");
            Assert(models.Items.Count==0&&colors.Items.Count==0,"empty pickers reproduced");
            Btn("IosAuto").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(saved.SequenceEqual(File.ReadAllLines(file)),"missing catalog does not erase the saved finish");
            Directory.Move(pending,frames);
            PaintApple(phone);
            Assert(SelectedApple==phone&&models.Items.Count==95&&colors.Items.Count==3&&
                phone.Model?.id=="iphone-17-pro"&&phone.Finish?.id=="deep-blue"&&phone.Art!=null,
                "same iPhone panel restores 95 models and the saved finish without restart");
            Assert(AndroidFrame.Phones.Length==57,"Android overview reloads 57 layouts");
            Window.Width=1090;Window.Height=745;
            await Task.Delay(150);
            CaptureUI(Get<ScrollViewer>("AppleDetails"),Path.Combine(dir,"appearance.png"),true);
            colors.SelectedIndex=2;
            Assert(phone.Finish?.id=="silver"&&File.ReadAllLines(file)[2]=="silver","picker change persisted");
            var check=Get<CheckBox>("IosFramed");
            check.IsChecked=false;check.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            Assert(!phone.Framed&&File.ReadAllLines(file)[0]=="0","hide phone frame");
            Btn("IosAuto").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(phone.Framed&&phone.Model.id=="iphone-17-pro"&&phone.Finish.id=="cosmic-orange","match model and restore default finish");
        }finally{File.Delete(file);}
    }
    internal async Task VerifyLink(string dir,bool enhanced){
        appleTick.Stop();timer.Stop();
        while(refreshingApple||polling)await Task.Delay(100);
        appleTick.Stop();timer.Stop();
        UpdateApple(new AppleCore.DeviceInfo[0],false);
        await CheckAppleIO(dir);
        var model=AppleFrame.Default("iPhone18,1",false);
        Assert(model!=null&&model.id=="iphone-17-pro","catalog maps iPhone18,1");
        Assert(AppleFrame.Variants(model).Length==3,"three iPhone 17 Pro finishes");
        Console.WriteLine("Models="+AppleFrame.Models.Length+" colors="+AppleFrame.Models.Sum(m=>AppleFrame.Variants(m).Length));
        Pane(5);appleTick.Stop();while(refreshingApple)await Task.Delay(50);
        CaptureUI((FrameworkElement)((FrameworkElement)Get<ScrollViewer>("ApplePane").Parent).Parent,
            Path.Combine(dir,"receiver.png"),true);Close();
        UpdateApple(new AppleCore.DeviceInfo[0],false);
        var host=new AppleCore.DeviceInfo{Udid="test-only-projection",Name="iPhone",Product="iPhone18,1",OS="27",Usb=0};
        UpdateApple(new[]{host},true);var device=iosList.Values.Single(item=>item.Wireless);
        paired=new[]{new ApplePeer{name="iPhone",productType="iPhone18,1",udid="11111111-2222222222222222"}};
        data=new Snapshot{Devices=new System.Collections.Generic.List<Device>{
            new Device{Id="test1",Links=new System.Collections.Generic.List<Port>{new Port{Status="device",Wifi=true,Address="demo",Info=new Info{Serial="test1",Name="Android 平板",Tablet=true,Model="Tablet",Level=74}}}},
            new Device{Id="test2",Links=new System.Collections.Generic.List<Port>{new Port{Status="device",Address="demo",Info=new Info{Serial="test2",Name="Android 手机",Model="Phone",Level=39}}}}}};
        selected=device.Key;Draw();
        Window.Width=980;Window.Height=670;await Task.Delay(100);
        Assert(Txt("Count").Text=="3"&&Get<StackPanel>("DeviceList").Children.Count==3&&SelectedApple==device&&Route==null,"shared device count / Apple has no Android route");
        CaptureUI((FrameworkElement)Window.Content,Path.Combine(dir,"ios-panel-small.png"));
        Window.Width=1100;Window.Height=759;await Task.Delay(100);
        CaptureUI((FrameworkElement)Window.Content,Path.Combine(dir,"ios-panel.png"));
        var cable=new AppleCore.DeviceInfo{Udid="33333333-4444444444444444",Name="iPhone",Product="iPhone18,1",OS="27",Usb=1};
        UpdateApple(new[]{cable},false);PaintApple(device);
        Assert(Btn("IosOpen").Content.ToString().Contains("AirPlay")&&Btn("IosAlternate").Content.ToString().Contains("USB"),"AirPlay to USB entry");
        Assert(Get<ComboBox>("IosRoutes").Items.Count==1&&Get<ComboBox>("IosRoutes").SelectedIndex<0,"explicit route choice, no auto binding");
        var wired=iosList.Values.Single(x=>!x.Wireless);selected=wired.Key;Draw();
        Assert(Btn("IosOpen").Content.ToString().Contains("USB")&&Btn("IosAlternate").Content.ToString().Contains("AirPlay"),"USB to AirPlay entry");
        UpdateApple(new AppleCore.DeviceInfo[0],false);selected=device.Key;Draw();
        Assert(SelectedApple==device&&iosList.Count==1,"USB removal preserves wireless sender");
        var tablet=new AppleItem{Id="air-test",Name="iPad",Product="iPad15,3",Wireless=true};
        SetControlChoices(tablet);
        Assert(Get<ComboBox>("IosTargets").Items.Count==0,"no iPhone control route on iPad");
        SetControlChoices(device);
        var control=Get<ComboBox>("IosColors");
        control.SelectedIndex=1;await Task.Delay(80);
        Assert(device.Finish?.id=="deep-blue"&&device.Art!=null,"panel color changes displayed device frame");
        control.SelectedIndex=0;
        if(File.Exists(ApplePref(device)))File.Delete(ApplePref(device));
        Pane(4);CaptureUI((FrameworkElement)Window.Content,Path.Combine(dir,"balls.png"));Close();
        Pane(1);CaptureUI((FrameworkElement)Window.Content,Path.Combine(dir,"settings.png"));Close();
        var opts=AppleCore.Options.Make(true,false);ulong id;
        AppleCore.Check(im_external_session_create("00000000-1111111111111111",ref opts,out id));
        var v=new AppleVideo("Lab",id,true,msg=>Console.WriteLine(msg),()=>{},()=>null,enhanced){
            ShowActivated=false,ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.Manual,Left=-14000,Top=10,Opacity=0};
        device.Video=v;v.Show();
        try{
            int w=498,h=1080;byte[] pattern=new byte[w*h*3/2];
            for(int n=w*h;n<pattern.Length;n++)pattern[n]=(byte)(n<w*h*5/4?172:95);
            for(int step=0;step<3;step++){
                var finish=AppleFrame.Variants(model)[step];var art=new AppleFrame(model,finish);v.SetFrame(art);
                Assert(!art.ScreenContains(.5,.036)&&art.ScreenContains(.5,.5),"sensor excluded and screen enabled "+finish.id);
                int prev=v.Presented;
                for(int t=0;t<9;t++){
                    for(int row=0;row<h;row++)for(int col=0;col<w;col++)
                        pattern[row*w+col]=(byte)(52+(row*80/h+col*60/w+t*4)%138);
                    AppleCore.Check(im_external_session_push(id,1,(uint)w,(uint)h,pattern,(uint)pattern.Length));
                    await Task.Delay(45);
                }
                for(int n=0;n<180&&v.Presented==prev;n++)await Task.Delay(50);
                Assert(v.Presented>prev,"I420 core to projection "+finish.id);
                await Task.Delay(step==0?3200:100);
                CaptureUI((FrameworkElement)v.Content,Path.Combine(dir,finish.id+".png"));
            }
            AppleCore.Check(im_external_session_push(id,7,(uint)h,(uint)w,pattern,(uint)pattern.Length));await Task.Delay(400);
            Assert(v.ActualWidth>v.ActualHeight,"landscape bounds");
            CaptureUI((FrameworkElement)v.Content,Path.Combine(dir,"rotation.png"));
            Console.WriteLine("WPF frames "+v.Presented+" "+v.Metrics);
            if(enhanced)Assert(v.Metrics.Contains("DLSS-NR"),"actual NR result");
        }finally{v.Close();device.Video=null;}
        UpdateApple(new AppleCore.DeviceInfo[0],true);
        Assert(iosList.Count==0,"removed disconnected AirPlay route");
    }
}
internal class LinkCheck {
    internal static bool OfflineDock { get; private set; }
    internal static bool LiveDock { get; private set; }
    [STAThread] public static int Main(string[] args){
        try{
            if(args.Length>1&&args[1]=="clip")return IsolatedClipboard.Run();
            OfflineDock=args.Length>1&&args[1]=="dock-preview";
            LiveDock=args.Length>1&&(args[1]=="desktop-live"||args[1]=="desktop-fixed"||args[1]=="desktop-airplay");
            if(LiveDock&&(args.Length<3||args.Length>4))throw new ArgumentException("Use outputDir desktop-live|desktop-fixed|desktop-airplay transport [stopFile]");
            Program.ResolveQR();var a=new Application();
            Directory.CreateDirectory(args[0]);var d=new Desk(0);var w=d.Window;
            w.ShowActivated=false;w.ShowInTaskbar=false;w.WindowStartupLocation=WindowStartupLocation.Manual;w.Left=-15000;w.Top=20;w.Opacity=0;
            w.Loaded+=async(s,e)=>{
                try{
                    if(LiveDock)await d.VerifyDesktopSession(args[0],args[2],args.Length==4?args[3]:null,args[1]!="desktop-fixed",args[1]=="desktop-airplay");
                    else if(OfflineDock||args.Length>1&&args[1]=="dock")await d.VerifyDockLayout(args[0]);
                    else if(args.Length>1&&args[1]=="android-frame")await d.CheckAndroidFrame(args[0]);
                    else if(args.Length>1&&args[1]=="frame-recovery")await d.VerifyFrameRecovery(args[0]);
                    else if(args.Length>1&&args[1]=="components")await d.VerifyComponents(args[0]);
                    else if(args.Length>1&&args[1]=="balls")await d.VerifyDeviceBalls(args[0]);
                    else await d.VerifyLink(args[0],args.Length>1&&args[1]=="nr");
                    a.Shutdown(0);
                }
                catch(Exception ex){Console.WriteLine(ex.ToString());a.Shutdown(1);}
            };
            return a.Run(w);
        }catch(Exception ex){Console.WriteLine(ex.ToString());return 1;}
    }
}
}
