using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DroidDesk {
internal static class FilePreview {
    static async Task Until(Func<bool> ok,string label){
        for(int i=0;i<250&&!ok();i++)await Task.Delay(80);
        if(!ok())throw new Exception("FAIL "+label);
        Console.WriteLine("PASS "+label);
    }
    static void Drop(FilePane target,FilePane origin,Entry item){
        // Exercise the same routed drop handler without moving the user's mouse.
        var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static;
        var pane=typeof(FilePane).GetField("dragging",flags);
        var files=typeof(FilePane).GetField("dragged",flags);
        var data=origin==null?new DataObject(DataFormats.FileDrop,new[]{item.Path}):new DataObject("AndroidDesk.InternalCopy","copy");
        try{
            pane.SetValue(null,origin);files.SetValue(null,new[]{item});
            var ctor=typeof(DragEventArgs).GetConstructors(System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).Single();
            var ev=(DragEventArgs)ctor.Invoke(new object[]{data,DragDropKeyStates.LeftMouseButton,DragDropEffects.Copy,target.Root,new Point(1,1)});
            ev.RoutedEvent=DragDrop.PreviewDropEvent;
            target.Root.RaiseEvent(ev);
            if(ev.Effects!=DragDropEffects.Copy)throw new Exception("drop rejected");
        }finally{pane.SetValue(null,null);files.SetValue(null,null);}
    }
    static void Click(Button b){
        if(!b.IsEnabled)throw new Exception("disabled "+b.Name);
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    static void Select(Desk desk,Port port){
        var list=(StackPanel)desk.Window.FindName("DeviceList");
        Click(list.Children.OfType<Button>().Single(x=>x.ToolTip.ToString().EndsWith("  ·  "+port.Key,StringComparison.Ordinal)));
    }
    public static async Task Disconnect(Desk desk,string dir){
        // A lab operator disconnects a disposable emulator after the "armed" signal.
        // No command in this test can disconnect a device.
        var ports=(await Task.Run(()=>Bridge.Scan(true))).Devices.SelectMany(x=>x.Links).Where(x=>x.Ready).ToArray();
        var a=ports.Single(x=>x.Emulated&&x.Address=="emulator-5556");
        var b=ports.Single(x=>x.Wifi&&x.Info.Model=="TB324ZC");
        Select(desk,a);
        var id="AndroidDesk-Test-"+Guid.NewGuid().ToString("N");
        var home=Path.Combine(dir,id);
        var remote="/sdcard/Download/"+id;
        var ea=new AdbFileEndpoint(a);var eb=new AdbFileEndpoint(b);var ct=CancellationToken.None;
        var local=new LocalFileEndpoint();
        local.Make(home,ct);ea.Make(remote,ct);eb.Make(remote,ct);
        var file=Path.Combine(home,"A.bin");var other=Path.Combine(home,"B.bin");
        using(var f=File.Create(file))f.SetLength(2147483648L);
        File.WriteAllText(other,"must never arrive");
        var sentinel=remote+"/A.bin";
        eb.WriteNew(sentinel,send=>send(new byte[]{5,4,3,2,1},5),ct);
        var before=eb.Require(sentinel,ct);var hash=eb.Hash(sentinel,5,ct);
        var fm=new FileManagerWindow(desk.Window,a,()=>desk.Route,home,remote);
        fm.Window.WindowStartupLocation=WindowStartupLocation.Manual;fm.Window.Left=-11000;fm.Window.Opacity=0;fm.Window.ShowInTaskbar=false;fm.Window.ShowActivated=false;fm.Window.Show();
        await Until(()=>fm.Right.Ready&&fm.Left.Ready,"A and B live");
        var j1=new TransferJob(local,file,ea,remote);var j2=new TransferJob(local,other,ea,remote);
        fm.Enqueue(j1);fm.Enqueue(j2);
        await Until(()=>j1.Count>2000000,"active upload to A");
        File.WriteAllText(Path.Combine(dir,"armed"),id);
        await Until(()=>!fm.Active&&desk.Route?.Same(b)==true&&!fm.Running,"automatic switch to B");
        if(j1.State!=Stage.Offline||j2.State!=Stage.Offline||!before.Same(eb.Get(sentinel,ct))||
            eb.Hash(sentinel,5,ct)!=hash||eb.List(remote,ct).Count!=1||fm.Right.Get<DataGrid>("Rows").Items.Count!=0)
            throw new Exception("cross target safety failure · "+j1.Status+" / "+j2.Status);
        Console.WriteLine("PASS A offline at "+j1.Count+" B, queued task stopped, B name/version/digest and count unchanged, pane cleared");
        fm.Window.Close();File.Delete(file);
    }
    public static async Task Run(Desk desk,string id,string dir,Action<Window,string> shot,bool meter=false){
        var snapshot=await Task.Run(()=>Bridge.Scan(true));
        var ports=snapshot.Devices.SelectMany(x=>x.Links).Where(x=>x.Ready).ToList();
        var port=ports.Single(p=>p.Transport==id);
        if(port.Info.Model!="TB324ZC"&&!port.Emulated)throw new Exception("test target rejected");
        foreach(var p in ports.Where(x=>x.Emulated||x.Info.Model=="TB324ZC")){
            Select(desk,p);
            var art=(Canvas)desk.Window.FindName(p.Info.Tablet?"TabletArt":"PhoneArt");
            if(art.Visibility!=Visibility.Visible)throw new Exception("wrong art");
            await Task.Delay(250);shot(desk.Window,p.Info.Tablet?"tablet":"phone");
        }
        Select(desk,port);
        if(desk.Route.Address!=port.Address){
            Click((Button)desk.Window.FindName(port.Wifi?"PreferWifi":"PreferUSB"));
        }
        if(!desk.Route.Same(port))throw new Exception("wrong route");
        var folder="AndroidDesk-Test-"+Guid.NewGuid().ToString("N");
        var local=Path.Combine(dir,folder);
        var remote="/sdcard/Download/"+folder;
        Directory.CreateDirectory(local);
        Directory.CreateDirectory(Path.Combine(local,"本次导出"));
        File.WriteAllText(Path.Combine(local,"传输记录.txt"),"AndroidDesk 文件预览 · UTF-8");
        File.WriteAllBytes(Path.Combine(local,"空文件.bin"),new byte[0]);
        var artFile=Path.Combine(local,"色彩样张.png");
        var visual=new DrawingVisual();
        using(var dc=visual.RenderOpen()){
            dc.DrawRectangle(new LinearGradientBrush(Colors.RoyalBlue,Colors.Turquoise,32),null,new Rect(0,0,320,200));
            dc.DrawEllipse(Brushes.White,null,new Point(240,62),25,25);
        }
        var bitmap=new RenderTargetBitmap(320,200,96,96,PixelFormats.Pbgra32);bitmap.Render(visual);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using(var file=File.Create(artFile))encoder.Save(file);
        var endpoint=new AdbFileEndpoint(port);
        await Task.Run(()=>endpoint.Make(remote,CancellationToken.None));
        Console.WriteLine("UI test "+folder+" "+(port.Emulated?"Emulator":port.Wifi?"Wi-Fi":"USB"));
        var view=new FileManagerWindow(desk.Window,port,()=>desk.Route,local,remote);
        view.Observe(port,snapshot);
        var w=view.Window;
        w.ShowActivated=false;w.ShowInTaskbar=false;w.WindowStartupLocation=WindowStartupLocation.Manual;
        w.Left=-11000;w.Top=10;w.Opacity=0;w.Show();
        try{
            var a=view.Left;var b=view.Right;
            var left=a.Get<DataGrid>("Rows");var right=b.Get<DataGrid>("Rows");
            await Until(()=>a.Ready&&b.Ready,"both panes");
            await Until(()=>left.Items.Cast<FileRow>().Single(x=>x.IsImage).Thumbnail!=null,"local image");
            left.SelectAll();Click(a.Get<Button>("Send"));
            await Until(()=>!view.Running,"batch idle");
            foreach(TransferRow row in view.Get<ListBox>("Jobs").Items)
                if(row.Job.State!=Stage.Done)throw new Exception(row.Job.Detail);
            await Until(()=>b.Ready&&right.Items.Count==4,"four remote entries");
            await Until(()=>right.Items.Cast<FileRow>().Single(x=>x.IsImage).Thumbnail!=null,"remote thumbnail");
            b.Get<TextBox>("Search").Text="记录";
            await Until(()=>right.Items.Count==1,"current directory search");
            right.SelectedIndex=0;
            var menu=right.ContextMenu;
            ((MenuItem)menu.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await Until(()=>w.OwnedWindows.OfType<Window>().Any(x=>x.Content is TextBox&&((TextBox)x.Content).Text.Contains("UTF-8")),"text preview");
            w.OwnedWindows.OfType<Window>().First().Close();
            b.Get<TextBox>("Search").Clear();
            await Until(()=>right.Items.Count==4,"clear search");
            right.SelectedItem=right.Items.Cast<FileRow>().Single(x=>x.IsImage);
            ((MenuItem)menu.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await Until(()=>w.OwnedWindows.OfType<Window>().Any(x=>x.Content is Image&&((Image)x.Content).Source!=null),"image preview");
            w.OwnedWindows.OfType<Window>().First().Close();
            Click(b.Get<Button>("Send"));
            await Until(()=>!view.Running&&File.Exists(Path.Combine(local,"色彩样张 (2).png")),"save to computer");
            if(!File.ReadAllBytes(artFile).SequenceEqual(File.ReadAllBytes(Path.Combine(local,"色彩样张 (2).png"))))throw new IOException();
            await Task.Delay(900);shot(w,"files");
            // Render a shareable capture without the device fingerprint or local path.
            var header=view.Get<TextBlock>("Channel");
            var old=header.Text;
            header.Text=port.Emulated?"模拟器":port.Wifi?"无线":"USB";
            shot(w,"files-public");
            if(meter){
                var file=Path.Combine(local,"传输测速.bin");
                await Task.Run(()=>{
                    var bytes=new byte[1048576];new Random(857).NextBytes(bytes);
                    using(var stream=new FileStream(file,FileMode.CreateNew)){
                        for(int i=0;i<512;i++){
                            Buffer.BlockCopy(BitConverter.GetBytes(i),0,bytes,0,4);
                            stream.Write(bytes,0,bytes.Length);
                        }
                    }
                });
                var ep=(AdbFileEndpoint)b.Endpoint;
                ep.TestRanges=port.Emulated;
                var job=new TransferJob(a.Endpoint,file,b.Endpoint,remote);
                view.Enqueue(job);
                var row=(TransferRow)view.Get<ListBox>("Jobs").SelectedItem;
                await Until(()=>row.History.Length>=3&&row.RateValue>0&&
                    view.Get<TextBlock>("BitRate").Text.Length>0,"measured throughput and live chart");
                shot(w,"meter");
                w.Width=930;w.Height=660;await Task.Delay(300);shot(w,"meter-small");
                w.Width=1250;w.Height=835;
                Click(view.Get<Button>("Cancel"));
                await Until(()=>!view.Running&&job.State==Stage.Cancelled,"UI cancel after samples");
                if(ep.List(remote,CancellationToken.None).Any(e=>FileNames.Reserved(e.Name)||e.Name=="传输测速.bin"))
                    throw new Exception("temporary transfer remained");
                File.Delete(file);
                var measured=await view.Measure(local);
                if(!measured.Contains("双向一致")||measured.Contains("清理未确认"))throw new Exception(measured);
                Console.WriteLine("PASS UI speed probe with cleanup");
                Click(view.Get<Button>("Clear"));
            }
            header.Text=old;
            w.Width=930;w.Height=660;await Task.Delay(250);shot(w,"files-small");
            var source=left.Items.Cast<FileRow>().Single(x=>x.Name=="传输记录.txt");
            Drop(b,a,source.Item);
            await Until(()=>!view.Running&&b.Ready&&right.Items.Count==5,"WPF internal drop to device");
            Drop(a,b,right.Items.Cast<FileRow>().First(x=>x.Name=="传输记录.txt").Item);
            await Until(()=>!view.Running&&a.Ready&&left.Items.Count==6,"WPF internal drop to PC");
            Drop(b,null,source.Item);
            await Until(()=>!view.Running&&b.Ready&&right.Items.Count==6,"WPF Explorer file drop");
            var empty=remote+"/本次导出";
            b.Go(empty);b.Go(remote);
            await Until(()=>b.Ready&&right.Items.Count==6,"discard late directory listing");
            Click(b.Get<Button>("Back"));
            await Until(()=>b.Ready&&right.Items.Count==0&&b.Current==empty,"history back");
            Click(b.Get<Button>("Forward"));
            await Until(()=>b.Ready&&right.Items.Count==6,"history forward");
            var many=Path.Combine(local,"长列表");Directory.CreateDirectory(many);
            await Task.Run(()=>{for(int i=0;i<3000;i++)using(File.Create(Path.Combine(many,"list-"+i.ToString("D4")+".txt"))){}});
            a.Go(many);
            await Until(()=>a.Ready&&left.Items.Count==3000,"3000 rows virtualized");
            left.ScrollIntoView(left.Items[2999]);
            a.Get<TextBox>("Search").Text="list-2929";
            await Until(()=>left.Items.Count==1,"filter long list");
            var stopped=meter?view.Measure(local):null;
            if(meter)await Until(()=>view.Get<ListBox>("Jobs").Items.Cast<TransferRow>().Any(row=>row.Job.Probe&&row.Job.Count>0&&!row.Job.Finished),"active probe before selection change");
            view.Observe(ports.FirstOrDefault(p=>p.Key!=port.Key));
            if(meter){
                var result=await stopped;
                if(!result.Contains("测速未完成")||result.Contains("清理未确认"))throw new Exception(result);
                Console.WriteLine("PASS selection change cancels probe, cleans original target");
            }
            await Until(()=>!view.Active&&right.Items.Count==0,"disconnect invalidates pane");
        }finally{w.Close();}
    }
}
}
