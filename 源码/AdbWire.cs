using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DroidDesk {
internal sealed class Disconnected : IOException {
    public Disconnected(string reason="设备或连接已改变，请在主面板重新确认"):base(reason){}
}

// This socket dies with the local server. Transport IDs must never be reused across servers.
internal sealed class AdbEpoch {
    volatile bool alive;
    public bool Alive=>alive;
    public static AdbEpoch Open(){
        var e=new AdbEpoch();
        try{
            var watch=new AdbWire(null,CancellationToken.None);
            watch.Service("host:track-devices-l");
            e.alive=true;
            Task.Run(async ()=>{
                using(watch)try{
                    var b=new byte[8192];
                    while(await watch.Stream.ReadAsync(b,0,b.Length)>0){}
                }catch(IOException){}finally{e.alive=false;}
            });
        }catch(IOException){}catch(SocketException){}
        return e;
    }
}

// ADB smart socket on localhost. Never fall back to transport-any or a changed serial.
// Sync v1 uses 64 KiB DATA frames, not a 32-bit total file length.
internal sealed class AdbWire : IDisposable {
    internal static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
    readonly TcpClient socket=new TcpClient();
    readonly CancellationTokenRegistration registration;
    internal readonly NetworkStream Stream;
    readonly byte[] header=new byte[8];
    public AdbWire(Port port,CancellationToken token,int timeout=30000){
        token.ThrowIfCancellationRequested();
        try{
            socket.NoDelay=true;
            socket.Connect(IPAddress.Loopback,5037);
            Stream=socket.GetStream();
            Stream.ReadTimeout=Stream.WriteTimeout=timeout;
            registration=token.Register(()=>socket.Close());
            if(port!=null){
                if(string.IsNullOrEmpty(port.Transport)||port.Epoch?.Alive!=true)throw new Disconnected();
                Service("host:transport-id:"+port.Transport);
                if(!port.Epoch.Alive)throw new Disconnected();
            }
        }catch{Dispose();throw;}
    }
    public void Dispose(){registration.Dispose();socket.Close();}
    void Exact(byte[] b,int n){
        for(int i=0;i<n;){
            int r=Stream.Read(b,i,n-i);
            if(r==0)throw new Disconnected("ADB 连接中断，未收到完整响应");
            i+=r;
        }
    }
    string Text(int n){
        if(n<0||n>65536)throw new InvalidDataException("ADB 响应过长");
        var b=new byte[n];Exact(b,n);return Utf8.GetString(b);
    }
    internal void Service(string name){
        var b=Utf8.GetBytes(name);
        if(b.Length>65535)throw new IOException("ADB 请求过长");
        Stream.Write(Encoding.ASCII.GetBytes(b.Length.ToString("x4")),0,4);
        Stream.Write(b,0,b.Length);
        var reply=Text(4);
        if(reply=="FAIL")throw new Disconnected("通道不可用 · "+Text(Convert.ToInt32(Text(4),16)).Short(128));
        if(reply!="OKAY")throw new InvalidDataException("ADB 服务响应异常");
    }
    public string Shell(string script,Action<byte[],int> sink=null,Action<Action<byte[],int>> source=null){
        Service("shell,v2,raw:"+script);
        // ADB shell v2 raw mode carries binary stdin and separates diagnostic output.
        // Close only stdin, then wait for the remote command's exit status.
        if(source!=null){
            var packet=new byte[65536+5];
            source((b,n)=>{
                if(n<=0||n>65536)throw new InvalidDataException();
                Buffer.BlockCopy(BitConverter.GetBytes(n),0,packet,1,4);
                Buffer.BlockCopy(b,0,packet,5,n);
                Stream.Write(packet,0,n+5);
            });
            Stream.Write(new byte[]{4,0,0,0,0},0,5);
        }
        using(var output=new MemoryStream())
        using(var error=new MemoryStream()){
            byte[] data=new byte[sink==null?65536:1<<20];
            while(true){
                Exact(header,5);
                int count=BitConverter.ToInt32(header,1),id=header[0];
                if(count<0||count>data.Length)throw new InvalidDataException("ADB 数据帧异常");
                Exact(data,count);
                if(id==3&&count==1){
                    var message=Utf8.GetString(error.ToArray()).Trim().Short(180);
                    if(data[0]==91)throw new Disconnected();
                    if(data[0]==92||message.Contains("Permission denied"))throw new UnauthorizedAccessException("权限不足，无法访问此目录或文件");
                    if(data[0]==93)throw new IOException("路径含链接或已越界");
                    if(data[0]==94)throw new IOException("目标已存在或原位置已改变");
                    if(data[0]!=0||message.Length!=0)throw new IOException(message.Length>0?message:"设备操作失败 · "+data[0]);
                    return Utf8.GetString(output.ToArray());
                }
                if(id!=1&&id!=2)throw new InvalidDataException("意外的 shell 数据帧");
                if(id==1&&sink!=null){sink(data,count);continue;}
                var dest=id==1?output:error;
                if(dest.Length+count>64*1024*1024)throw new IOException("目录记录过多，请缩小浏览范围");
                dest.Write(data,0,count);
            }
        }
    }
    void Frame(string id,int size,byte[] data=null){
        Encoding.ASCII.GetBytes(id,0,4,header,0);
        Buffer.BlockCopy(BitConverter.GetBytes(size),0,header,4,4);
        Stream.Write(header,0,8);
        if(data!=null)Stream.Write(data,0,size);
    }
    int Response(string expected){
        Exact(header,8);
        var code=Encoding.ASCII.GetString(header,0,4);
        var n=BitConverter.ToInt32(header,4);
        if(code=="FAIL")throw new IOException("设备传输失败 · "+Text(n).Short(150));
        if(code=="DONE"&&expected=="DATA")return -1;
        if(code!=expected||n<0||n>65536)throw new InvalidDataException("文件同步响应异常");
        return n;
    }
    void Request(string operation,string path){
        var name=Utf8.GetBytes(path);
        if(name.Length>1024)throw new PathTooLongException("设备路径超过 ADB sync 限制");
        Service("sync:");Frame(operation,name.Length,name);
    }
    public void Pull(string path,Action<byte[],int> receive){
        Request("RECV",path);
        var b=new byte[65536];
        int n;
        while((n=Response("DATA"))>=0){Exact(b,n);receive(b,n);}
    }
    public void Push(string path,Action<Action<byte[],int>> read){
        Request("SEND",path+",33188");
        read((b,n)=>{if(n>65536)throw new InvalidDataException();Frame("DATA",n,b);});
        Frame("DONE",checked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        Response("OKAY");
    }
}
}
