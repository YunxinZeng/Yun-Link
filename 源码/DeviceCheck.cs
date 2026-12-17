using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Diagnostics;
using System.Security.Cryptography;

namespace DroidDesk {
// Explicit opt-in only. No implicit target, no writes outside two newly created roots.
internal static class DeviceCheck {
    static readonly CancellationToken ct=CancellationToken.None;
    static void Assert(bool ok,string label){
        if(!ok)throw new Exception("FAIL "+label);
        Console.WriteLine("PASS "+label);
    }
    static TransferJob Run(TransferQueue q,TransferJob job){
        q.Enqueue(job).GetAwaiter().GetResult();
        if(job.State!=Stage.Done)throw new Exception(job.Status+" "+job.Detail+" "+job.Result);
        Console.WriteLine("PASS "+job.Operation+" "+job.Count+" B "+job.Clock.Elapsed.TotalSeconds.ToString("F3")+" s "+job.Digest);
        if(job.Count>=(128L<<20))Console.WriteLine("{0} lanes={1} data={2:F3}s rate={3:F2} MiB/s verify={4:F3}s",
            job.From is AdbFileEndpoint?"download":"upload",job.Lanes,job.DataClock.Elapsed.TotalSeconds,
            job.Count/1048576.0/job.DataClock.Elapsed.TotalSeconds,job.VerifyClock.Elapsed.TotalSeconds);
        return job;
    }
    public static void Test(string transport,string localRoot,bool large,bool striped=false){
        var port=Bridge.Scan(true).Devices.SelectMany(d=>d.Links).Single(p=>p.Ready&&p.Transport==transport);
        if(!port.Emulated&&port.Info.Model!="TB324ZC")throw new Exception("Only the designated Y700 or an isolated emulator may run this test");
        var r=new AdbFileEndpoint(port);var l=new LocalFileEndpoint();
        var id="AndroidDesk-Test-"+Guid.NewGuid().ToString("N");
        var remote=r.Join("/sdcard/Download",id);var home=l.Join(Path.GetFullPath(localRoot),id);
        var q=new TransferQueue();
        Console.WriteLine("Model "+port.Info.Model+" Android "+port.Info.Android+" link "+(port.Emulated?"emulator":port.Wifi?"Wi-Fi":"USB")+" test "+id);
        if(port.Emulated&&(large||striped)){r.TestRanges=true;Console.WriteLine("Test-only: exercise range code over emulator ADB, no radio benchmark");}
        l.Make(home,ct);r.Make(remote,ct);
        Assert(r.List(remote,ct).Count==0,"empty test root");
        string src=l.Join(home,"中文 & ' (🚀)"),leaf="混合 & ' (🧩).bin";
        l.Make(src,ct);
        l.Make(l.Join(src,"空目录"),ct);
        File.WriteAllBytes(l.Join(src,"empty.txt"),new byte[0]);
        var binary=new byte[300001];new Random(47).NextBytes(binary);
        File.WriteAllBytes(l.Join(src,leaf),binary);
        var up=Run(q,new TransferJob(l,src,r,remote));
        var again=Run(q,new TransferJob(r,up.Result,r,remote));
        Assert(again.Result!=up.Result,"keep both");
        var renamed=Run(q,new TransferJob(r,again.Result,r,remote,null,Conflict.KeepBoth,Work.Move,"移 动"));
        var recycle=Run(q,new TransferJob(r,renamed.Result,r,remote,null,Conflict.KeepBoth,Work.Recycle));
        Assert(r.Get(renamed.Result,ct)==null,"recoverable removal");
        var restore=Run(q,new TransferJob(r,recycle.Result,r,remote,null,Conflict.KeepBoth,Work.Restore));
        var down=Run(q,new TransferJob(r,restore.Result,l,home));
        Assert(File.ReadAllBytes(l.Join(down.Result,leaf)).SequenceEqual(binary)&&Directory.Exists(l.Join(down.Result,"空目录"))&&
            new FileInfo(l.Join(down.Result,"empty.txt")).Length==0,"directory roundtrip, empty, Unicode, binary exact");
        var skip=new TransferJob(l,src,r,remote,null,Conflict.Skip);
        q.Enqueue(skip).Wait();
        Assert(skip.State==Stage.Skipped,"skip existing");
        if(!large&&!striped)return;

        long size=large?(1L<<32)+131071:(256L<<20)+13;
        Assert(l.Free(home,ct)>size*2+(2L<<30)&&r.Free(remote,ct)>size+(2L<<30),"large file capacity");
        var file=l.Join(home,large?"test-4GiB.bin":"test-256MiB.bin");
        var buffer=new byte[1024*1024];new Random(12).NextBytes(buffer);
        using(var stream=new FileStream(file,FileMode.CreateNew)){
            for(long i=0;i<size;i+=buffer.Length){
                Buffer.BlockCopy(BitConverter.GetBytes(i),0,buffer,0,8);
                stream.Write(buffer,0,(int)Math.Min(buffer.Length,size-i));
            }
        }
        var cancelled=new TransferJob(l,file,r,remote);
        var operation=q.Enqueue(cancelled);
        SpinWait.SpinUntil(()=>Interlocked.Read(ref cancelled.Count)>4194304||operation.IsCompleted,30000);
        cancelled.Stop.Cancel();operation.Wait();
        Console.WriteLine("cancel state "+cancelled.State+" count="+cancelled.Count+" "+cancelled.Detail);
        Assert(cancelled.State==Stage.Cancelled&&cancelled.Count>0&&r.Get(r.Join(remote,l.Leaf(file)),ct)==null&&
            !r.List(remote,ct).Any(e=>FileNames.Reserved(e.Name)),"cancel active upload and clean stage");
        var big=Run(q,cancelled.Again(r,r));
        var cancelledDownload=new TransferJob(r,big.Result,l,home);
        var pull=q.Enqueue(cancelledDownload);
        SpinWait.SpinUntil(()=>Interlocked.Read(ref cancelledDownload.Count)>4194304||pull.IsCompleted,30000);
        cancelledDownload.Stop.Cancel();pull.Wait();
        Assert(cancelledDownload.State==Stage.Cancelled&&cancelledDownload.Count>0&&
            !l.List(home,ct).Any(e=>FileNames.Reserved(e.Name))&&l.Hash(file,size,ct)==big.Digest,
            "cancel active download, clean stage and preserve original");
        var back=Run(q,cancelledDownload.Again(r,r));
        Assert(big.Count==size&&back.Count==size&&big.Digest==back.Digest&&big.Digest==l.Hash(file,size,ct),"verified on both endpoints and returned copy · "+big.Lanes+" lanes");
        // Remove only the generated large artifacts after all verification has succeeded.
        if(r.Require(big.Result,ct).Size==size&&big.Result==r.Join(remote,l.Leaf(file))){
            var trash=Run(q,new TransferJob(r,big.Result,r,remote,null,Conflict.KeepBoth,Work.Recycle));
            var bin=r.Require(trash.Result,ct);
            if(Transfers.Original(r,bin,ct,out var item)==big.Result&&item.Size==size){
                r.RemoveOwned(item.Path,false,ct);r.RemoveOwned(r.Join(bin.Path,"restore.ad"),false,ct);r.RemoveOwned(bin.Path,true,ct);
            }
        }
        if(l.Parent(back.Result)==home&&back.Result!=file){File.Delete(back.Result);File.Delete(file);}
        Console.WriteLine("PASS large test file cleanup");
    }
}
}
