using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Linq;

namespace DroidDesk {
// A zero requests automatic selection. A desktop field overrides the same field from Android.
internal sealed class StreamQuality {
    [DllImport("DeskMedia.dll")] static extern int DesktopHz();
    public int Width,Height,Fps,Mbps,Kbps,Codec;
    public bool Advanced,Hdr,Adaptive;
    public static StreamQuality ReadSession(string header){
        if(header==null||!header.StartsWith("2,",StringComparison.Ordinal))return null;
        if(header.Length>110)throw new ArgumentException("串流请求过长");
        var fields=header.Split(',');
        int[] n=new int[11];
        if(fields.Length!=n.Length||!Enumerable.Range(0,n.Length).All(i=>int.TryParse(fields[i],NumberStyles.None,CultureInfo.InvariantCulture,out n[i]))
            ||n[1]<1||n[1]>16384||n[2]<1||n[2]>16384||n[3]<1||n[3]>1000
            ||n[4]<16||n[4]>7680||n[5]<16||n[5]>7680||n[4]%2!=0||n[5]%2!=0
            ||n[6]<1||n[6]>1000||n[7]<500||n[7]>800000||n[8]>4||n[9]>1||n[10]>1)
            throw new ArgumentException("串流参数无效，请检查宽高、帧率和码率");
        return new StreamQuality{Advanced=true,Width=n[4],Height=n[5],Fps=n[6],Kbps=n[7],Mbps=(n[7]+500)/1000,Codec=n[8],Hdr=n[9]==1,Adaptive=n[10]==1};
    }
    public string Description=>Width+"x"+Height+" fps="+Fps+" kbps="+Kbps+" codec="+Codec+" hdr="+Hdr+" adaptive="+Adaptive;
    public static int Refresh(){
        try{var r=DesktopHz();return r>=24&&r<=500?r:0;}catch{return 0;}
    }
    public bool Valid=>((Width==0&&Height==0)||(Width>=320&&Width<=3840&&Height>=240&&Height<=2160&&Width%2==0&&Height%2==0))
        &&Fps>=0&&Fps<=240&&Mbps>=0&&Mbps<=300;
    public static StreamQuality Parse(string width,string height,string frame,string mbps){
        int Number(string s){if(string.IsNullOrWhiteSpace(s))return 0;
            int n;return int.TryParse(s.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out n)?n:-1;}
        var q=new StreamQuality{Width=Number(width),Height=Number(height),Fps=Number(frame),Mbps=Number(mbps)};
        if(!q.Valid)throw new ArgumentException("宽高请同时留空或输入 320×240 至 3840×2160 的偶数，帧率 1–240，码率 1–300 Mbps");
        return q;
    }
    public StreamQuality Resolve(int sw,int sh,int sourceHz,string header,int capWidth,int capFps){
        // Version 2 carries the resolved V+ request, including the display orientation.
        // Hardware availability is established by opening an encoder, not inferred from desktop Hz.
        var session=ReadSession(header);
        if(session!=null){
            if(Width>0){session.Width=Width;session.Height=Height;}
            if(Fps>0)session.Fps=Fps;
            if(Mbps>0){session.Kbps=Mbps*1000;session.Mbps=Mbps;}
            if(capFps>0)session.Fps=Math.Min(capFps,session.Fps);
            return session;
        }
        int panelW=1920,panelH=1080,panelHz=60;
        var mobile=new StreamQuality();
        if(!string.IsNullOrEmpty(header)&&header.Length<90){
            var fields=header.Split(',');
            int[] n=new int[7];
            if(fields.Length==7&&Enumerable.Range(0,7).All(i=>int.TryParse(fields[i],NumberStyles.None,CultureInfo.InvariantCulture,out n[i]))
                &&n[0]>=320&&n[0]<=16384&&n[1]>=240&&n[1]<=16384&&n[2]>=24&&n[2]<=500){
                panelW=n[0];panelH=n[1];panelHz=n[2];
                var incoming=new StreamQuality{Width=n[3],Height=n[4],Fps=n[5],Mbps=n[6]};
                if(incoming.Valid)mobile=incoming;
            }
        }
        var selected=Width>0?this:mobile;
        var result=new StreamQuality{Width=selected.Width,Height=selected.Height};
        if(result.Width==0){
            int maxWidth=Math.Min(3840,Math.Min(panelW,capWidth>0?capWidth:int.MaxValue));
            int maxHeight=Math.Min(2160,Math.Min(panelH,capWidth>0?capWidth*9/16:int.MaxValue));
            double scale=Math.Min(1.0,Math.Min(maxWidth/(double)sw,maxHeight/(double)sh));
            result.Width=Math.Max(2,Math.Min(maxWidth/2,(int)Math.Round(sw*scale/2))*2);
            result.Height=Math.Max(2,Math.Min(maxHeight/2,(int)Math.Round(sh*scale/2))*2);
        }
        int target=Fps>0?Fps:mobile.Fps>0?mobile.Fps:240;
        int limit=Math.Min(panelHz,sourceHz>0?sourceHz:60);
        if(capFps>0)limit=Math.Min(limit,capFps);
        result.Fps=Math.Max(1,Math.Min(limit,target));
        // Scale by active image area, not by the black bars of a custom canvas.
        double fit=Math.Min(result.Width/(double)sw,result.Height/(double)sh);
        double pixels=sw*(double)sh*fit*fit;
        int autoRate=(int)Math.Round(18*(pixels/(1920*1080))*Math.Pow(result.Fps/60.0,.8));
        result.Mbps=Mbps>0?Mbps:mobile.Mbps>0?mobile.Mbps:Math.Max(4,Math.Min(150,autoRate));
        result.Kbps=result.Mbps*1000;
        return result;
    }
    public static bool Point(int sw,int sh,int width,int height,ref int x,ref int y){
        if(width<=0||height<=0)return false;
        double scale=Math.Min(width/(double)sw,height/(double)sh);
        int dw=2*(int)Math.Round(sw*scale/2,MidpointRounding.AwayFromZero);
        int dh=2*(int)Math.Round(sh*scale/2,MidpointRounding.AwayFromZero);
        if(dw<2||dh<2)return false;
        x=(x*width-((width-dw)/2)*10000)/dw;
        y=(y*height-((height-dh)/2)*10000)/dh;
        return x>=0&&x<=10000&&y>=0&&y<=10000;
    }
}
}
