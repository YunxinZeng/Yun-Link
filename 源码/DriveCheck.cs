using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading;

namespace DroidDesk {
internal static class DriveCheck {
    static readonly CancellationToken ct=CancellationToken.None;
    static void WaitForWrite(NativeDrive drive){
        Thread.Sleep(700);
        for(int i=0;i<300&&drive.Busy;i++)Thread.Sleep(100);
        if(drive.Busy||drive.NeedsReview)throw new IOException(drive.Last);
    }
    public static void Test(string transport,string stage,bool ranges=false){
        var port=Bridge.Scan(true).Devices.SelectMany(x=>x.Links).Single(x=>x.Ready&&x.Transport==transport&&
            (x.Emulated||x.Info.Model=="TB324ZC"));
        var ep=new AdbFileEndpoint(port);
        var dir="/sdcard/Download/AndroidDesk-Test-"+Guid.NewGuid().ToString("N");
        ep.Make(dir,ct);
        Console.WriteLine("Native drive · "+dir+" Wi-Fi="+port.Wifi);
        ep.Make(dir+"/原有目录",ct);
        ep.WriteNew(dir+"/原有目录/check.bin",send=>send(new byte[]{1,2,3},3),ct);
        var initial=new byte[88888];new Random(35).NextBytes(initial);
        ep.WriteNew(dir+"/remote.bin",send=>{
            send(initial.Take(60000).ToArray(),60000);
            send(initial.Skip(60000).ToArray(),initial.Length-60000);
        },ct);
        const long bytes=(160L<<20)+31;
        string expected=null;
        if(ranges){
            ep.TestRanges=port.Emulated;
            var data=new byte[65536];new Random(13).NextBytes(data);
            ep.WriteNew(dir+"/range.bin",send=>{
                for(long i=0;i<bytes;i+=data.Length){
                    Buffer.BlockCopy(BitConverter.GetBytes(i),0,data,0,8);
                    send(data,(int)Math.Min(data.Length,bytes-i));
                }
            },ct);
            expected=ep.Hash(dir+"/range.bin",bytes,ct);
        }
        string root;
        using(var d=new NativeDrive(ep,dir,Path.GetFullPath(stage))){
            d.Trace=Console.WriteLine;d.Start();root=d.Letter+@"\";
            if(!File.ReadAllBytes(root+"remote.bin").SequenceEqual(initial))throw new IOException("read mismatch");
            Console.WriteLine("PASS uncached native read");
            if(ranges){
                using(var s=File.OpenRead(root+"range.bin"))
                using(var sha=new System.Security.Cryptography.SHA256Cng()){
                    if(s.Length!=bytes||FileNames.Hex(sha.ComputeHash(s))!=expected)throw new IOException("ordered read mismatch");
                }
                Console.WriteLine("PASS ordered native read "+bytes+" B SHA-256 "+expected);
            }
            // An independent client triggers on-demand population for the nested directory.
            var start=new ProcessStartInfo(typeof(DriveCheck).Assembly.Location,"--nested "+d.Letter){UseShellExecute=false,CreateNoWindow=true};
            using(var client=Process.Start(start)){
                if(!client.WaitForExit(60000)||client.ExitCode!=0)throw new IOException("nested read");
            }
            Console.WriteLine("PASS child process subfolder read");
            File.WriteAllText(root+"remote.bin","updated");WaitForWrite(d);
            if(ep.Get(dir+"/remote.bin",ct).Size!=7)throw new IOException("edit");
            var bin=ep.List(dir,ct).Single(x=>FileNames.Reserved(x.Name));
            if(Transfers.Original(ep,bin,ct,out var original)!=dir+"/remote.bin"||
               !ep.Bytes(original.Path,200000,ct).SequenceEqual(initial))throw new IOException("original not protected");
            Console.WriteLine("PASS editing hydrated file and preserving old bytes");
            var name="测试 & ' (🚀).txt";var path=root+name;
            var data=Enumerable.Range(0,130000).Select(i=>(byte)i).ToArray();
            File.WriteAllBytes(path,data);WaitForWrite(d);
            if(!ep.Bytes(dir+"/"+name,200000,ct).SequenceEqual(data))throw new IOException("write mismatch");
            Console.WriteLine("PASS native write");
            File.WriteAllText(path,"new");WaitForWrite(d);
            if(AdbWire.Utf8.GetString(ep.Bytes(dir+"/"+name,200000,ct))!="new")throw new IOException("rewrite");
            Console.WriteLine("PASS overwrite");
            Directory.CreateDirectory(root+"新建");WaitForWrite(d);
            File.Move(path,root+"新建\\moved.txt");WaitForWrite(d);
            if(ep.Get(dir+"/新建/moved.txt",ct)==null)throw new IOException("move");
            Console.WriteLine("PASS mkdir and move");
            File.Delete(root+"新建\\moved.txt");WaitForWrite(d);
            if(ep.Get(dir+"/新建/moved.txt",ct)!=null||!ep.List(dir+"/新建",ct).Any(x=>FileNames.Reserved(x.Name)))throw new IOException("recycle");
            Console.WriteLine("PASS safe delete");
        }
        if(Environment.GetLogicalDrives().Contains(root))throw new IOException("still mapped");
        Console.WriteLine("PASS unmount");
    }
    public static int Nested(string letter){
        if(!System.Text.RegularExpressions.Regex.IsMatch(letter,"^[G-Z]:$"))return 1;
        try{
            var folder=letter+@"\原有目录";
            return Directory.GetFiles(folder).Length==1&&File.ReadAllBytes(folder+@"\check.bin").SequenceEqual(new byte[]{1,2,3})?0:1;
        }catch{return 1;}
    }
}
}
