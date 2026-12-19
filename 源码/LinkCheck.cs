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
            Assert(header.IsVisible&&Route.Same(device.Route(preferUSB)),"device connection controls on selected Y700");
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
        var menu=DockShortcuts(Route);
        Assert(menu.PlacementTarget==button&&menu.Items.Count==7&&
            ((MenuItem)menu.Items[0]).Header.ToString()=="应用市场"&&((MenuItem)menu.Items[1]).Header.ToString()=="文件管理器",
            "dock menu exposes market and file manager");
        Assert(((MenuItem)menu.Items[2]).Header.ToString().Contains("外屏应用全屏")&&
               ((TextBlock)menu.Items[6]).Text.Contains("Ctrl + Alt + Q"),"external app confirmation entry and return hint");
        Assert(((MenuItem)menu.Items[3]).Header.ToString()=="开启自动全屏…"&&!Btn("DockStop").IsVisible,"automatic fullscreen starts off");
        Assert(((MenuItem)menu.Items[4]).Header.ToString()=="无线桌面到电脑" && Btn("WirelessDesktopButton").IsEnabled,
            "physical wireless shortcut and keyboard menu");
        menu.IsOpen=true;
        try{
            await Task.Delay(220);
            Assert(menu.IsOpen&&menu.ActualWidth>=210&&menu.ActualHeight>120,"dock menu rendered");
            CaptureUI(menu,Path.Combine(dir,"dock-menu.png"),true);
        }finally{menu.IsOpen=false;}
        // Simulate the session lifetime, without polling the attached device.
        using(var session=new System.Threading.CancellationTokenSource()){
            dockAuto=session;dockAutoPort=Route;Show("DockStop",true);Window.UpdateLayout();
            var stop=Btn("DockStop");
            Assert(stop.IsVisible&&stop.IsEnabled&&stop.TranslatePoint(new Point(),header).X>85&&
                ((MenuItem)DockShortcuts(Route).Items[3]).Header.ToString()=="停止自动全屏","visible stop action fits narrow header");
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
        ((MenuItem)menu.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert(!busy&&Txt("Notice").Text.Contains("设备已改变"),"stale menu cannot send requests after the selected device disappears");
        current=device;Controls();
        Assert(button.IsEnabled&&expand.IsEnabled,"dock available on reconnect");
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
        CaptureUI((FrameworkElement)Window.Content,Path.Combine(dir,"receiver.png"));Close();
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
    [STAThread] public static int Main(string[] args){
        try{
            if(args.Length>1&&args[1]=="clip")return IsolatedClipboard.Run();
            Program.ResolveQR();var a=new Application();
            Directory.CreateDirectory(args[0]);var d=new Desk(0);var w=d.Window;
            w.ShowActivated=false;w.ShowInTaskbar=false;w.WindowStartupLocation=WindowStartupLocation.Manual;w.Left=-15000;w.Top=20;w.Opacity=0;
            w.Loaded+=async(s,e)=>{
                try{
                    if(args.Length>1&&args[1]=="dock")await d.VerifyDockLayout(args[0]);
                    else if(args.Length>1&&args[1]=="android-frame")await d.CheckAndroidFrame(args[0]);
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
