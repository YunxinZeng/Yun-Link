using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Collections.Generic;

namespace DroidDesk {
internal static class FileChecks {
    sealed class Fault : LocalFileEndpoint {
        public bool Full,BadHash,Lost,Fail;
        public Action Mid;
        public override long Free(string path,CancellationToken ct)=>Full?0:base.Free(path,ct);
        public override string Hash(string path,long length,CancellationToken ct)=>BadHash?"corrupt":base.Hash(path,length,ct);
        public override void Read(string path,Action<byte[],int> consume,CancellationToken ct){
            base.Read(path,(b,n)=>{
                consume(b,n);
                var action=Mid;Mid=null;action?.Invoke();
                if(Fail)throw new IOException("ADB process failed");
                if(Lost)throw new Disconnected();
            },ct);
        }
    }
    static void Assert(bool ok,string name){
        if(!ok)throw new Exception("FAIL "+name);
        Console.WriteLine("PASS "+name);
    }
    static bool Reject(Action f){try{f();return false;}catch{return true;}}
    static void CheckUploadRanges(){
        foreach(int lanes in new[]{4,8})
        foreach(long bytes in new[]{0L,1L,512L<<20,(1L<<32)+131071,30150691111L}){
            var ranges=new UploadRanges(bytes,lanes);
            var parts=new System.Collections.Concurrent.ConcurrentDictionary<long,long>();
            Parallel.For(0,lanes,i=>{
                while(ranges.Take(out long offset,out long count)){
                    if(count<=0||count>(272L<<20)||!parts.TryAdd(offset,count))throw new Exception("invalid or duplicate range");
                }
            });
            long next=0;
            foreach(var pair in parts.OrderBy(p=>p.Key)){
                if(pair.Key!=next)throw new Exception("gap or overlap");
                next=checked(next+pair.Value);
            }
            if(next!=bytes||bytes>=(512L<<20)&&parts.Count<=lanes)throw new Exception("wrong scheduled length");
        }
        Assert(true,"concurrent upload ranges cover odd lengths and >4 GiB exactly once");
    }
    public static void Test(){
        var root=Path.Combine(Path.GetTempPath(),"AndroidDesk-Check-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try{Run(root);}finally{
            if(Path.GetDirectoryName(root).TrimEnd('\\')==Path.GetTempPath().TrimEnd('\\')&&Path.GetFileName(root).StartsWith("AndroidDesk-Check-"))
                Directory.Delete(@"\\?\"+root,true);
        }
    }
    static void Run(string dir){
        CheckUploadRanges();
        var local=new Fault();var remote=new Fault();var ct=CancellationToken.None;
        var deep=dir;
        for(int depth=0;depth<5;depth++){deep=local.Join(deep,new string('d',48));local.Make(deep,ct);}
        var nested=local.Join(deep,"长路径.txt");
        local.WriteNew(nested,send=>send(new byte[]{3,5,7},3),ct);
        var copied=new TransferJob(local,nested,remote,deep);
        new TransferQueue().Enqueue(copied).Wait();
        Assert(copied.State==Stage.Done&&copied.Result.Length>260&&File.ReadAllBytes(LocalFileEndpoint.Native(copied.Result)).SequenceEqual(new byte[]{3,5,7}),"long path copy, stage, SHA and rename");
        var usb=Bridge.ParseList("A device model:phone transport_id:101\n10.0.0.1:33456 device model:phone transport_id:102\n10.0.0.1:33456 device model:phone transport_id:103");
        foreach(var port in usb)port.Info=new Info{Serial="A",RawSerial="A",Boot="b"};
        Assert(Bridge.Group(usb.Take(2).ToList()).Count==1&&!usb[0].Same(usb[1])&&!usb[1].Same(usb[2]),"channel and reused address create distinct sessions");
        usb[1].Info.Anonymous=usb[2].Info.Anonymous=true;
        Assert(Bridge.Group(usb).Count==3,"no merge on model or IP");
        Assert(Bridge.IsTablet("tablet","x",1200,480)&&Bridge.IsTablet("","x",1600,360)&&
            !Bridge.IsTablet("emulator","x",1080,420)&&!Bridge.IsTablet("phone","x",1600,360),"tablet and phone classification");
        var ep=new AdbFileEndpoint(usb[0]);
        var record=string.Join("\0",new[]{"-rw-r--r--","4295098367","1797420200.123456789","40","/sdcard/a & ' (🚀)\n中文",""});
        var file=ep.Decode(record,"/sdcard",false).Single();
        Assert(file.Size==(1L<<32)+131071&&file.Name.Contains("\n")&&Reject(()=>ep.Decode(record.TrimEnd('\0'),"/sdcard",false)),"NUL boundaries, 64 bit sizes and truncated frame");
        var counter=new TransferJob(local,"source",remote,"destination");
        for(int i=0;i<65539;i++)Interlocked.Add(ref counter.Count,65536);
        Assert(counter.Count==4295163904L,"synthetic 4 GiB counter");
        Assert(new[]{"NUL.txt","COM1.log","Aux","..","bad.","bad ","dir/child","a:b","\\server","nul .txt"}.All(n=>Reject(()=>FileNames.Validate(n,true))),"Windows unsafe names rejected");
        Assert(AdbFileEndpoint.Q("a'b")=="'a'\\''b'","Android single quote escape");
        var folder=Path.Combine(dir,"dest");var other=Path.Combine(dir,"other");
        Directory.CreateDirectory(folder);Directory.CreateDirectory(other);
        string src=Path.Combine(dir,"中文 & ' (🚀).bin"),name=Path.GetFileName(src);
        string dst=Path.Combine(folder,name),bFile=Path.Combine(other,name);
        var data=new byte[512001];new Random(9).NextBytes(data);
        File.WriteAllBytes(src,data);File.WriteAllText(dst,"ORIGINAL");File.WriteAllText(bFile,"B");
        var queue=new TransferQueue();
        Func<TransferJob> job=()=>new TransferJob(local,src,remote,folder,null,Conflict.ReplaceFile);
        Action<TransferJob,Stage,string> run=(j,state,label)=>{
            queue.Enqueue(j).Wait();
            Assert(j.State==state&&File.ReadAllText(dst)=="ORIGINAL"&&!Directory.GetFileSystemEntries(folder).Any(x=>x.Contains(".AndroidDesk-part-")),label);
        };
        remote.Full=true;run(job(),Stage.Failed,"out of space protects original");remote.Full=false;
        remote.BadHash=true;run(job(),Stage.Failed,"digest mismatch protects original");remote.BadHash=false;
        local.Fail=true;var failed=job();run(failed,Stage.Failed,"mid-stream failure protects original");local.Fail=false;
        local.Lost=true;run(job(),Stage.Offline,"offline does not commit");local.Lost=false;queue=new TransferQueue();
        var cancel=job();local.Mid=()=>cancel.Stop.Cancel();
        run(cancel,Stage.Cancelled,"active cancellation protects original");
        var foreign=Path.Combine(folder,".AndroidDesk-part-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(foreign);File.WriteAllText(Path.Combine(foreign,"old"),"old");
        var j1=job();var j2=job();var block=new ManualResetEventSlim();
        local.Mid=()=>block.Wait(5000);
        var active=queue.Enqueue(j1);var waiting=queue.Enqueue(j2);
        SpinWait.SpinUntil(()=>j1.Count!=0,2000);
        queue.Disconnect();block.Set();Task.WaitAll(active,waiting);
        Assert(j1.State==Stage.Offline&&j2.State==Stage.Offline&&File.ReadAllText(dst)=="ORIGINAL"&&
            Directory.GetFiles(other).Length==1&&File.ReadAllText(bFile)=="B"&&File.Exists(Path.Combine(foreign,"old")),"A disconnect, B untouched, no foreign cleanup");
        queue=new TransferQueue();
        var change=new ChangingSource();
        var stale=new TransferJob(change,src,remote,folder,null,Conflict.ReplaceFile);
        queue.Enqueue(stale).Wait();
        Assert(stale.State==Stage.Failed&&File.ReadAllText(dst)=="ORIGINAL","source mutation detected");
        File.WriteAllBytes(src,data);
        var retry=failed.Again(remote,remote);queue.Enqueue(retry).Wait();
        Assert(retry.State==Stage.Done&&File.ReadAllBytes(dst).SequenceEqual(data),"retry and confirmed local replace");
        var recycle=new TransferJob(remote,dst,remote,folder,null,Conflict.KeepBoth,Work.Recycle);
        queue.Enqueue(recycle).Wait();
        var recover=new TransferJob(remote,recycle.Result,remote,folder,null,Conflict.KeepBoth,Work.Restore);
        queue.Enqueue(recover).Wait();
        Assert(recover.State==Stage.Done&&File.ReadAllBytes(dst).SequenceEqual(data),"local recycle and restore");
        var many=Path.Combine(dir,"many");Directory.CreateDirectory(many);
        for(int i=0;i<2500;i++)using(File.Create(Path.Combine(many,i+".txt"))){}
        var timer=Stopwatch.StartNew();
        int count=local.List(many,ct).Count;
        Assert(count==2500,"2500 local entries "+timer.ElapsedMilliseconds+" ms");
    }
    sealed class ChangingSource : LocalFileEndpoint {
        public override void Read(string path,Action<byte[],int> consume,CancellationToken ct){
            base.Read(path,consume,ct);File.AppendAllText(path,"changed");
        }
    }
}
}
