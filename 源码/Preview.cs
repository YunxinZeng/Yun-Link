using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Threading.Tasks;
using System.Linq;
namespace DroidDesk {
internal class Preview {
    static Window w;static string dir;
    static T Get<T>(string id)=>(T)w.FindName(id);
    static void Click(string name){var b=Get<Button>(name);if(!b.IsEnabled)throw new Exception("disabled "+name);b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
    static void WirelessShot(string name){
        w.UpdateLayout();
        var pane=Get<StackPanel>("WirelessPane");
        var image=new RenderTargetBitmap((int)Math.Ceiling(pane.ActualWidth),(int)Math.Ceiling(pane.ActualHeight),96,96,PixelFormats.Pbgra32);
        var picture=new DrawingVisual();
        using(var dc=picture.RenderOpen()){
            var box=new Rect(0,0,pane.ActualWidth,pane.ActualHeight);
            dc.DrawRectangle(Brushes.White,null,box);
            dc.DrawRectangle(new VisualBrush(pane),null,box);
        }
        image.Render(picture);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));
        using(var file=File.Create(Path.Combine(dir,name+".png")))encoder.Save(file);
    }
    static void Shot(string name,Window targetWindow=null){
        var source=targetWindow??w;source.UpdateLayout();var grid=(Grid)source.Content;
        var target=new RenderTargetBitmap((int)Math.Ceiling(grid.ActualWidth),(int)Math.Ceiling(grid.ActualHeight),96,96,PixelFormats.Pbgra32);
        target.Render(grid);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(target));
        using(var f=File.Create(Path.Combine(dir,name+".png")))png.Save(f);
        Console.WriteLine(name+" "+target.PixelWidth+"x"+target.PixelHeight);
    }
    [STAThread] public static void Main(string[] args) {
        LocalFileEndpoint.EnableLongPaths();
        Program.ResolveQR();
        dir=args[0];Directory.CreateDirectory(dir);
        var a=new Application();var desk=new Desk(0);w=desk.Window;
        w.ShowActivated=false;w.ShowInTaskbar=false;w.WindowStartupLocation=WindowStartupLocation.Manual;w.Left=-11000;w.Top=30;w.Opacity=0;
        w.Loaded+=async(s,e)=>{
            try{
                for(var i=0;i<70&&Get<TextBlock>("Time").Text=="";i++)await Task.Delay(200);
                await Task.Delay(280);
                Console.WriteLine(Get<TextBlock>("Notice").Text);
                if(args.Length>1&&args[1]=="pair-wait"){
                    w.Width=980;w.Height=670;
                    Click("Pair");
                    for(int i=0;i<100&&!Get<TextBlock>("PairStatus").Text.Contains("尚未收到配对请求");i++)await Task.Delay(200);
                    if(!Get<TextBlock>("PairStatus").Text.Contains("尚未收到配对请求"))throw new Exception("missing QR recovery");
                    var pane=Get<StackPanel>("WirelessPane");
                    var qr=Get<Image>("QR");
                    if(qr.Source==null||pane.ActualHeight+80>w.ActualHeight)throw new Exception("QR layout");
                    // Render just the panel, with the actual invitation hidden.
                    qr.Visibility=Visibility.Hidden;
                    WirelessShot("waiting");
                    qr.Visibility=Visibility.Visible;
                    Click("NewQR");
                    if(!Get<TextBlock>("PairStatus").Text.Contains("等待手机扫码"))throw new Exception("renewal");
                    Click("Tab1");Click("SendCode");
                    if(!Get<TextBlock>("PairStatus").Text.Contains("六位"))throw new Exception("pin validation");
                    desk.ShowPairedOffline(new PairedOffline());
                    await Task.Delay(2600);
                    if(qr.Source!=null||Get<TextBox>("Address").Text!=""||!Get<TextBlock>("PairStatus").Text.Contains("连接端口"))
                        throw new Exception("stale phone or QR");
                    if(Get<StackPanel>("PinRow").IsVisible||!Get<TextBlock>("PairStatus").Text.Contains("已配对，尚未连接"))
                        throw new Exception("paired but offline");
                    if(Get<StackPanel>("Found").Children.Count!=0)throw new Exception("unrelated device offered during recovery");
                    WirelessShot("paired");
                    if(args.Length==3&&args[2]=="phone"){
                        var snapshot=await Task.Run(()=>Bridge.Scan(true));
                        var phone=snapshot.Devices.Single(d=>d.Wireless!=null&&d.Info.Model=="V2166BA");
                        var tablet=snapshot.Devices.Single(d=>d.Wireless!=null&&d.Info.Model=="TB324ZC");
                        var serial=phone.Wireless.Address;
                        const string marker="._adb-tls-connect._tcp";
                        if(!serial.EndsWith(marker,StringComparison.Ordinal))throw new Exception("expected named TLS transport");
                        var name=serial.Substring(0,serial.Length-marker.Length);
                        var pending=new PairedOffline(name);
                        if(!pending.Matches(phone.Wireless)||pending.Matches(tablet.Wireless))throw new Exception("wrong phone identity");
                        desk.ShowPairedOffline(pending);
                        await Task.Delay(300);
                        if(!desk.Route.Same(phone.Wireless)||pane.IsVisible||Get<TextBlock>("AirState").Text!="使用中")throw new Exception("phone not selected");
                        Console.WriteLine("PASS simulated pending state selects live V2166BA wireless transport, not the live tablet");
                    }
                    Click("ClosePane");
                    Console.WriteLine("PASS QR wait hint, renewal, PIN validation, simulated paired-offline guidance, direct address empty and stale QR cleared");
                    return;
                }
                Shot("main");
                Click("Access");await Task.Delay(170);Shot("access");
                if(w.FindName("InspectFoundation")!=null||w.FindName("FoundationPort")!=null)throw new Exception("External host probe exposed");
                if(!Get<Button>("DeskInvite").IsVisible)throw new Exception("LAN entry");
                Click("ClosePane");
                Click("Pair");await Task.Delay(220);Shot("pair");
                Click("Tab1");await Task.Delay(100);Shot("pin");Click("SendCode");
                if(!Get<TextBlock>("PairStatus").Text.Contains("六位"))throw new Exception("code validation");
                Click("Tab2");await Task.Delay(100);Shot("direct");Click("ClosePane");
                Click("Options");await Task.Delay(120);Shot("options");Click("ClosePane");
                w.Width=980;w.Height=670;await Task.Delay(290);Shot("small");
                if(args.Length>1&&args[1]=="drop-lab")await FilePreview.Disconnect(desk,dir);
                if(args.Length>1&&args[1]=="files"){
                    await FilePreview.Run(desk,args[2],dir,(win,name)=>Shot(name,win),args.Length>3&&args[3]=="--meter");
                }
                if(args.Length>1&&args[1]=="live"){
                    if(Get<TextBlock>("AirState").Text!="使用中")throw new Exception("wrong transport");
                    Click("Shot");await Task.Delay(2600);Console.WriteLine(Get<TextBlock>("Notice").Text);
                    Click("AirAction");await Task.Delay(3300);Shot("usb");
                    if(Get<TextBlock>("AirState").Text!="未连接")throw new Exception("disconnect");
                    Click("AirAction");await Task.Delay(5500);Shot("return");
                    if(Get<TextBlock>("AirState").Text!="使用中")throw new Exception("reconnect");
                }
            }catch(Exception ex){Console.WriteLine(ex);Environment.ExitCode=1;}
            finally{w.Close();}
        };
        a.Run(w);
    }
}
}
