using System;
using System.Linq;
namespace DroidDesk {
internal static class TouchChecks {
    static void Require(bool test,string what){if(!test)throw new Exception("Touch: "+what);}
    public static void Test(){
        int[] frame=null;int n=0;
        using(var t=new TouchChannel(3440,1440,1920,1080,(p,count)=>{frame=p.Take(count*7).ToArray();n=count;return 0;})){
            Require(t.Process("mt 2,3000,200,512,60,30")&&frame==null,"ignore letterbox");
            Require(t.Process("mt 2,3000,5000,512,60,30")&&frame==null,"ignore until released");
            t.Process("mt");
            Require(t.Process("mt 2,3000,5000,512,60,30")&&n==1&&frame[3]==0,"first down");
            Require(t.Process("mt 2,3100,5000,512,60,30 29,6900,5000,500,30,30")&&n==2&&frame[3]==1&&frame[10]==0,"second down");
            Require(t.Process("mt 29,2000,5000,20,60,30 2,8000,5000,512,60,30")&&n==2&&frame[0]==2&&frame[1]>frame[8]&&frame[7]==29,"crossed");
            int last=frame[1];
            Require(t.Process("mt 29,3000,5000,512,60,30")&&n==2&&frame[1]==last&&frame[3]==2&&frame[10]==1,"lift first");
            Require(t.Process("mt")&&n==1&&frame[0]==29&&frame[3]==2,"lift last");
            string all="mt"+string.Concat(Enumerable.Range(0,10).Select(i=>" "+(31-i)+",5000,5000,512,60,30"));
            Require(t.Process(all)&&n==10&&frame[1]==1719&&frame[2]==719,"ten down");
            Require(t.Process(all)&&n==10&&frame[3]==1,"held");
            Require(!t.Process(all+" 1,5000,5000,512,60,30")&&n==10&&frame[3]==3,"overflow cancel");
            Require(!t.Process("mt 2,3000,5000,20,60,30 2,3000,5000,20,60,30"),"duplicate ID");
            Require(t.Process(all)&&t.Process("reset")&&n==10&&frame[66]==3,"reset all");
            Require(t.Process(all),"restart");
        }
        Require(n==10&&frame[3]==3,"disconnect");
        var q=new StreamQuality().Resolve(3440,1440,120,"2560,1600,165,0,0,0,0",0,0);
        Require(q.Width==2560&&q.Height==1072&&q.Fps==120,"auto");
        q=StreamQuality.Parse("1920","1080","90","27").Resolve(3440,1440,120,"2560,1600,165,0,0,0,0",0,0);
        Require(q.Width==1920&&q.Height==1080&&q.Fps==90&&q.Mbps==27,"custom");
        q=new StreamQuality().Resolve(3440,1440,60,"2,2560,1600,165,3440,1440,165,85000,3,0,1",0,0);
        Require(q.Width==3440&&q.Height==1440&&q.Kbps==85000&&q.Fps==165&&q.Codec==3&&q.Adaptive,"V+ resolved request");
        q=StreamQuality.ReadSession("2,2560,1600,165,1440,3440,165,500,2,1,0");
        Require(q.Width==1440&&q.Height==3440&&q.Kbps==500&&q.Hdr,"portrait and 0.5 Mbps");
        foreach(var malformed in new[]{"2,2560,1600,165,3441,1440,165,85000,3,0,1","2,2560,1600,165,3440,1440,165,85000,3,0,1,1","2,1","2,2560,1600,165,3440,1440,165,850000,3,0,1"}){
            try{StreamQuality.ReadSession(malformed);throw new Exception("invalid request accepted");}catch(ArgumentException){}
        }
        Console.WriteLine("PASS V+ session parser, fractional rate, invalid requests");
        Console.WriteLine("PASS touch frames, ten contacts, crossing, partial lift, held, cancel, bars, malformed, disconnect and quality");
    }
}
}
