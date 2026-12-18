// Clipboard testing uses a private WPF DataObject and the real ADB relay.
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Input;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Threading;
namespace DroidDesk {
internal partial class Desk {
    internal async Task CheckAppleIO(string dir){
        var peer=new ApplePeer{udid="11111111-2222222222222222"};
        var record=new Dictionary<string,object>{{"udid",peer.udid},{"gateOpen",true},{"transport","wireless"},{"protocol",2}};
        Assert(AppleInput.Match(record,peer),"HID expected authorized wireless target");
        record["gateOpen"]=false;Assert(!AppleInput.Match(record,peer),"reject closed control gate");
        record["gateOpen"]=true;record["udid"]="33333333-4444444444444444";Assert(!AppleInput.Match(record,peer),"reject different control device");
        record["udid"]=peer.udid;record["transport"]="usb";Assert(!AppleInput.Match(record,peer),"reject changed control transport");
        var frame=AppleInput.Encode(new{schema="iphoneMirror.touch.v2",kind="keyboard_batch",usages=new[]{AppleInput.Usage(Key.A),AppleInput.Usage(Key.LeftCtrl)}});
        Assert(BitConverter.ToInt32(frame,0)==frame.Length-4&&Encoding.UTF8.GetString(frame,4,frame.Length-4).Contains("[4,227]"),"keyboard usages and little-endian framing");
        var raw=Enumerable.Range(0,197057).Select(i=>(byte)(i%251)).ToArray();
        var item=new AppleEntry{Name="test.bin",Path="folder/test.bin",Size=raw.Length,Modified="version1"};
        var dst=Path.Combine(dir,"document-"+Guid.NewGuid().ToString("N")+".bin");
        var targetMarker="version1";
        Task<Dictionary<string,object>> Read(long pos){
            int off=checked((int)pos);int amount=Math.Min(192*1024,raw.Length-off);
            return Task.FromResult(new Dictionary<string,object>{
                {"offset",pos},{"size",raw.Length},{"path",item.Path},{"modified",pos==0?item.Modified:targetMarker},
                {"data",Convert.ToBase64String(raw,off,amount)},{"eof",off+amount==raw.Length}});
        }
        try{
            targetMarker="version2";
            bool failed=false;
            try{await SaveAppleFile(item,dst,Read,()=>true,n=>{});}catch(IOException){failed=true;}
            Assert(failed&&!File.Exists(dst),"changed remote version not committed");
            targetMarker=item.Modified;
            await SaveAppleFile(item,dst,Read,()=>true,n=>{});
            Assert(File.ReadAllBytes(dst).SequenceEqual(raw),"document transfer across 192 KiB boundary");
            failed=false;
            try{await SaveAppleFile(item,dst,Read,()=>true,n=>{});}catch(IOException){failed=true;}
            Assert(failed&&File.ReadAllBytes(dst).SequenceEqual(raw),"preserve existing destination");
            Assert(ParseEntry(new Dictionary<string,object>{{"name",".."},{"path","folder/.."},{"type","directory"},{"size",0}},"folder")==null,"reject traversal");
        }finally{if(File.Exists(dst)&&File.ReadAllBytes(dst).SequenceEqual(raw))File.Delete(dst);}
    }
    internal async Task VerifyDeviceBalls(string dir){
        timer.Stop();appleTick.Stop();
        while(polling||refreshingApple)await Task.Delay(100);
        var test=data.Devices.Where(x=>x.Ready&&x.Wired?.Emulated==true&&
           (x.Info.Name=="Android17-Lab"||x.Info.Name=="Android17")).ToArray();
        var d1=test.Single(x=>x.Info.Name=="Android17-Lab");
        var d2=test.Single(x=>x.Info.Name=="Android17");
        var p=d1.Wired;var q=d2.Wired;
        var a=DeviceKey(d1);var b=DeviceKey(d2);
        Assert(!p.Same(q)&&a!=b,"separate VM identities");
        data.Devices=test.ToList();selected=d2.Id;Draw();
        ShowBall(a);ShowBall(b);
        Console.WriteLine("balls "+balls.Count+" / active "+balls.ContainsKey(a)+" "+balls.ContainsKey(b)+" / match "+ForBall(a)?.Same(p)+" "+ForBall(b)?.Same(q));
        Assert(balls.Count==2&&ForBall(a).Same(p)&&ForBall(b).Same(q),"two active balls bound independently");
        Assert(p.Info.Level>=0&&q.Info.Level>=0,"battery values from both transports");
        CaptureUI((FrameworkElement)balls[a].Content,Path.Combine(dir,"device-ball.png"));
        Pane(4);CaptureUI((FrameworkElement)Window.Content,Path.Combine(dir,"device-balls.png"));Close();
        var local=Path.Combine(dir,"LinkDesk-probe-"+Guid.NewGuid().ToString("N")+".txt");
        var name=Path.GetFileName(local);
        string remote="/sdcard/Download/"+name;
        var bytes=Encoding.UTF8.GetBytes("LinkDesk · 双端隔离 "+Guid.NewGuid().ToString("N"));
        var endpoint=new AdbFileEndpoint(p);
        var other=new AdbFileEndpoint(q);
        var ct=CancellationToken.None;
        File.WriteAllBytes(local,bytes);
        Assert(endpoint.Get(remote,ct)==null&&other.Get(remote,ct)==null,"empty destination on both test VMs");
        try{
            var view=await SendFromBall(a,p,new[]{local});
            selected=d1.Id;Draw();selected=d2.Id;Draw();
            for(int i=0;i<200&&view.Running;i++)await Task.Delay(100);
            Assert(view.Active&&view.Bound.Same(p)&&!view.Running,"transfer survives main selection switch");
            Assert(endpoint.Bytes(remote,4096,ct).SequenceEqual(bytes),"ball send verified at Android17-Lab / Download");
            Assert(other.Get(remote,ct)==null,"no write to selected Android17");
            view.Window.Close();
            SyncCompanions(new Snapshot{Devices=new System.Collections.Generic.List<Device>{d2}});
            Assert(ForBall(a)==null&&ForBall(b).Same(q),"offline route cannot transfer to remaining device");
            HideBall(b);Assert(balls.Count==0,"remove last ball");
        }finally{
            if(endpoint.Get(remote,ct)!=null&&endpoint.Bytes(remote,4096,ct).SequenceEqual(bytes)&&
               p.Info.Name=="Android17-Lab"&&p.Epoch.Alive)Bridge.Run(p.Pinned+"shell rm -f "+remote);
            if(File.Exists(local)&&File.ReadAllBytes(local).SequenceEqual(bytes))File.Delete(local);
        }
    }
}
internal static class IsolatedClipboard {
    public static int Run(){
        uint sequence=1;
        var local=new DataObject();
        local.SetText("old test value");
        Action<string> write=text=>{local=new DataObject();local.SetText(text);sequence++;};
        var port=Bridge.Scan(true).Devices.Single(d=>d.Wired?.Emulated==true&&d.Info?.Name=="Android17-Lab").Wired;
        var a=new Application();var w=new Window();
        a.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        string state="";int acks=0;
        var link=new ClipboardLink(w,port,(source,text,end)=>{
            Console.WriteLine("status "+text);state=text;
            if(text.Contains("已复制到设备"))acks++;
        },()=>sequence,()=>local,data=>{local=(DataObject)data;sequence++;});
        w.Dispatcher.BeginInvoke(new Action(async()=>{
            try {
                Console.WriteLine("WPF DataObject adapter, system clipboard untouched");
                link.Start();
                for(int i=0;i<200&&state=="";i++)await Task.Delay(90);
                if(!state.StartsWith("正在共享"))throw new Exception("clipboard startup");
                await Task.Delay(500);
                if(acks!=0)throw new Exception("previous text leaked");
                write("LinkDesk 私有剪贴板测试\nA+1 😃");
                for(int i=0;i<80&&acks<1;i++)await Task.Delay(100);
                if(acks!=1)throw new Exception("text ack missing");
                var img=BitmapSource.Create(256,128,96,96,PixelFormats.Bgra32,null,Enumerable.Range(0,256*128*4).Select(x=>(byte)(x%4==3?255:(x%199))).ToArray(),1024);
                local=new DataObject();local.SetImage(img);sequence++;
                var encoded=ClipboardLink.Take(local);
                var decoded=ClipboardLink.AsData(2,encoded.Skip(5).ToArray());
                if(decoded.GetImage()?.PixelWidth!=256)throw new Exception("PNG formatting");
                for(int i=0;i<80&&acks<2;i++)await Task.Delay(100);
                if(acks!=2)throw new Exception("image ack missing");
                Console.WriteLine("PASS new text and image to emulator");
                link.Dispose();
                write("Stop isolation");
                await Task.Delay(650);
                if(acks!=2)throw new Exception("transfer after stop");
                Console.WriteLine("PASS stop prevents further writes");
                a.Shutdown(0);
            }catch(Exception ex){Console.WriteLine(ex.ToString());link.Dispose();a.Shutdown(1);}
        }));
        return a.Run();
    }
}
}
