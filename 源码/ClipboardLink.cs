using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using System.Collections.Concurrent;

namespace DroidDesk {
// ADB advanced mode only. Clipboard data goes to one pinned shell through a binary pipe.
// Never invoke shell with clipboard contents, sync existing content or auto-resume.
internal sealed class ClipboardLink:IDisposable {
    internal readonly Port Device;
    readonly Window owner;
    readonly Action<ClipboardLink,string,bool> note;
    readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(230)};
    readonly BlockingCollection<byte[]> outgoing=new BlockingCollection<byte[]>(2);
    readonly CancellationTokenSource cancel=new CancellationTokenSource();
    readonly object gate=new object();
    const int MaxText=262144,MaxImage=8388608;
    Process process;
    uint sequence;
    volatile bool ready,closed;
    [DllImport("user32.dll")]static extern uint GetClipboardSequenceNumber();
    readonly Func<uint> currentSequence;
    readonly Func<IDataObject> currentData;
    readonly Action<IDataObject> setData;
    public ClipboardLink(Window window,Port device,Action<ClipboardLink,string,bool> changed)
      :this(window,device,changed,GetClipboardSequenceNumber,Clipboard.GetDataObject,d=>Clipboard.SetDataObject(d,true)){}
    internal ClipboardLink(Window window,Port device,Action<ClipboardLink,string,bool> changed,
        Func<uint> sequenceNumber,Func<IDataObject> get,Action<IDataObject> put){
        currentSequence=sequenceNumber;currentData=get;setData=put;
        owner=window;Device=device;note=changed;
        timer.Tick+=(s,e)=>OnCopy();
    }
    void UI(Action call){
        if(!closed&&!owner.Dispatcher.HasShutdownStarted)owner.Dispatcher.BeginInvoke(new Action(()=>{if(!closed)call();}));
    }
    public async void Start(){
        try{
            await Task.Run((Action)Connect);
        }catch(Exception){
            if(!closed)note(this,"共享未连接，请核对 Android 9 以上系统、调试授权和输入组件。",true);
        }
    }
    internal static Process Open(Port p,string server,CancellationToken token){
        if(p?.Epoch?.Alive!=true||!File.Exists(server)||p.Info.Api<28||string.IsNullOrEmpty(p.Transport))
            throw new IOException("缺少输入组件或可用的 Android 9 以上调试连接");
        string slot="/data/local/tmp/linkdesk-clip-"+Guid.NewGuid().ToString("N")+".jar";
        token.ThrowIfCancellationRequested();
        Bridge.Run(p.Pinned+"push \""+server+"\" "+slot,12000);
        try{
            token.ThrowIfCancellationRequested();
            if(!p.Epoch.Alive)throw new IOException();
            string args=p.Pinned+"shell -T \"CLASSPATH="+slot+" app_process / com.genymobile.scrcpy.DeskClipboard\"";
            var psi=Bridge.Config(Bridge.Adb,args);
            psi.RedirectStandardInput=psi.RedirectStandardOutput=psi.RedirectStandardError=true;
            var child=Process.Start(psi);
            child.BeginErrorReadLine();
            return child;
        }catch{
            if(p.Epoch.Alive)try{Bridge.Run(p.Pinned+"shell rm -f "+slot,2000);}catch{}
            throw;
        }
    }
    void Connect(){
        using(var child=Open(Device,ImeRelay.Server,cancel.Token)){
            lock(gate){
                if(closed){try{child.Kill();}catch{}return;}
                process=child;
            }
            try{
                var input=child.StandardOutput.BaseStream;
                var output=child.StandardInput.BaseStream;
                using(var timeout=new System.Threading.Timer(_=>{if(!ready)Kill();},null,15000,Timeout.Infinite)){
                    int type;var packet=Read(input,out type);if(type!=3||packet.Length!=0)throw new IOException();
                    ready=true;
                }
                UI(()=>{sequence=currentSequence();timer.Start();note(this,"正在共享新复制的文字和图片",false);});
                var writer=Task.Run(()=>{
                    try{
                        foreach(var frame in outgoing.GetConsumingEnumerable(cancel.Token)){
                            if(closed||!Device.Epoch.Alive)break;
                            var encoded=Convert.ToBase64String(frame,5,frame.Length-5);
                            byte[] ascii=Encoding.ASCII.GetBytes(frame[0].ToString()+encoded.Length.ToString("X8")+encoded);
                            output.Write(ascii,0,ascii.Length);output.Flush();
                        }
                    }catch(Exception){Kill();}
                });
                while(!closed&&Device.Epoch.Alive){
                    int kind;byte[] bytes=Read(input,out kind);
                    uint observed=currentSequence();
                    owner.Dispatcher.Invoke(new Action(()=>{
                        if(closed||!Device.Epoch.Alive)return;
                        if(kind==1||kind==2){
                            if(sequence!=observed||observed!=currentSequence()){
                                note(this,"本机已复制新内容，未覆盖",false);return;
                            }
                            try{
                                setData(AsData(kind,bytes));sequence=currentSequence();
                                note(this,kind==1?"文字已复制到电脑":"图片已复制到电脑",false);
                            }catch{note(this,"电脑剪贴板忙或内容不支持，请重新复制",false);}
                        }else if(kind==5)note(this,bytes.Length==1&&bytes[0]==2?"图片已复制到设备":"文字已复制到设备",false);
                        else if(kind==4||kind==6)note(this,"未传送。文字上限 256 KiB，图片上限 8 MiB。发送图片需新版安卓端。",false);
                    }));
                }
            }finally{
                lock(gate)process=null;
                cancel.Cancel();
                try{if(!child.HasExited)child.Kill();}catch{}
                UI(()=>note(this,"连接已中断，剪贴板共享已停止",true));
            }
        }
    }
    internal static byte[] Read(Stream input,out int type){
        type=input.ReadByte()-48;
        if(type<1||type>6)throw new IOException("无效的剪贴板消息");
        int size=0;
        for(int i=0;i<8;i++){
            int n=input.ReadByte();
            int v=n>=48&&n<=57?n-48:n>=65&&n<=70?n-55:-1;
            if(v<0||size>MaxImage)throw new InvalidDataException();
            size=(size<<4)|v;
        }
        int cap=type==1?MaxText:type==2?MaxImage:1;
        if(size<0||size>4*((cap+2)/3)||size%4!=0)throw new IOException("剪贴板内容过大");
        var bytes=new byte[size];
        for(int at=0;at<size;){
            int got=input.Read(bytes,at,size-at);if(got<=0)throw new EndOfStreamException();at+=got;
        }
        var plain=Convert.FromBase64String(Encoding.ASCII.GetString(bytes));
        if(plain.Length>cap)throw new InvalidDataException();
        return plain;
    }
    internal static byte[] Pack(int type,byte[] payload){
        int n=payload.Length;
        if(n==0||(type!=1&&type!=2)||n>(type==1?MaxText:MaxImage))throw new IOException("内容过大或为空");
        var bytes=new byte[n+5];bytes[0]=(byte)type;
        for(int i=0;i<4;i++)bytes[i+1]=(byte)(n>>(24-i*8));
        Buffer.BlockCopy(payload,0,bytes,5,n);return bytes;
    }
    internal static void Put(int type,byte[] payload)=>Clipboard.SetDataObject(AsData(type,payload),true);
    internal static DataObject AsData(int type,byte[] payload){
        var data=new DataObject();
        if(type==1)data.SetText(new UTF8Encoding(false,true).GetString(payload));
        else {
            if(payload.Length<33||payload[0]!=137||payload[1]!=80||payload[2]!=78||payload[3]!=71)throw new IOException();
            uint w=0,h=0;
            for(int i=0;i<4;i++){w=(w<<8)|payload[16+i];h=(h<<8)|payload[20+i];}
            if(w==0||h==0||(long)w*h>16777216||w>16384||h>16384)throw new IOException();
            using(var ms=new MemoryStream(payload,false)){
                var frame=new PngBitmapDecoder(ms,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames[0];
                data.SetImage(frame);data.SetData("PNG",new MemoryStream(payload));
            }
        }
        return data;
    }
    internal static byte[] Take()=>Take(Clipboard.GetDataObject());
    internal static byte[] Take(IDataObject data){
        if(data==null||data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing")||data.GetDataPresent(DataFormats.FileDrop))return null;
        if(data.GetDataPresent("PNG")&&data.GetData("PNG") is MemoryStream png)
            return Pack(2,png.ToArray());
        if(data.GetDataPresent(DataFormats.Bitmap)){
            var img=data.GetData(DataFormats.Bitmap) as BitmapSource;if(img==null||img.PixelWidth*(long)img.PixelHeight>16777216)throw new IOException();
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(img));
            using(var ms=new MemoryStream()){encoder.Save(ms);return Pack(2,ms.ToArray());}
        }
        if(!data.GetDataPresent(DataFormats.UnicodeText))return null;
        var text=data.GetData(DataFormats.UnicodeText) as string;
        return string.IsNullOrEmpty(text)?null:Pack(1,Encoding.UTF8.GetBytes(text));
    }
    void OnCopy(){
        if(closed||!ready)return;
        if(!Device.Epoch.Alive){note(this,"连接已断开",true);return;}
        uint next=currentSequence();if(sequence==next)return;
        try{
            var frame=Take(currentData());
            if(currentSequence()!=next)return;
            sequence=next;
            if(frame==null)return;
            if(!outgoing.TryAdd(frame))note(this,"复制过快，请重新复制",false);
        }catch(ExternalException){}catch(Exception){sequence=next;note(this,"未传送。请检查图片格式或内容大小。",false);}
    }
    void Kill(){lock(gate){try{if(process!=null&&!process.HasExited)process.Kill();}catch{}}}
    public void Dispose(){
        if(closed)return;closed=true;timer.Stop();cancel.Cancel();Kill();
    }
}
}
