#if LOCAL_TEST
using System;
using System.IO;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Net;
namespace DroidDesk {
internal partial class Desk {
    internal void StartCoreCheck(string host,string id){
        var path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"core-lab.log");
        var sync=new object();
        Action<string> log=s=>{lock(sync)File.AppendAllText(path,DateTime.UtcNow.ToString("HH:mm:ss.fff")+" "+s+"\n");};
        Window.ShowActivated=false;
        Window.Loaded+=async (sender,args)=>{
            StreamHost h=null;
            try{
                IPAddress address;int transport;
                if(!IPAddress.TryParse(host,out address)||!LocalIP(address)||!int.TryParse(id,out transport)||transport<1)throw new ArgumentException();
                h=new StreamHost(null,0,0,true,false,address){Observe=log};
                stream=h;
                await Task.Run(()=>h.Start());
                log("run pid="+Process.GetCurrentProcess().Id+" port="+h.ListeningPort+" audio=true control=false");
                await Task.Run(()=>h.ProvisionTest(transport));
                log("invited");
                var t=Stopwatch.StartNew();
                while(!h.Finished&&!h.Connected&&t.Elapsed.TotalSeconds<80)await Task.Delay(100);
                t.Restart();
                while(!h.Finished&&h.Connected&&t.Elapsed.TotalSeconds<24)await Task.Delay(100);
                log("end frames="+h.Frames+" presented="+h.Rendered+" audio="+h.AudioPackets);
            }catch(Exception ex){log("error="+ex.GetType().Name+" hr="+ex.HResult.ToString("X8"));}
            finally{if(h!=null)h.Dispose();stream=null;Window.Close();}
        };
    }
}
}
#endif
