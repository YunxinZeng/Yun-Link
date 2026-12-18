// LinkDesk original vector housings. Uses numeric model dimensions only.
using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
class DrawFrames {
 public class Catalog {public Model[] frames;}
 public class Model { public string id,assetId,defaultColorId; public int frameWidth,frameHeight,screenWidth,screenHeight,screenX,screenY; public Model[] colors,displayModes; }
 static GraphicsPath Box(float x,float y,float w,float h,float r){
    float d=Math.Min(Math.Min(w,h),2*r);var p=new GraphicsPath();
    p.AddArc(x,y,d,d,180,90);p.AddArc(x+w-d,y,d,d,270,90);p.AddArc(x+w-d,y+h-d,d,d,0,90);p.AddArc(x,y+h-d,d,d,90,90);p.CloseFigure();return p;
 }
 static void Fill(Graphics g,Brush b,float x,float y,float w,float h,float r){using(var p=Box(x,y,w,h,r))g.FillPath(b,p);}
 static void Draw(string dir,Model m,Model c,Color color){
    var b=c.frameWidth>0?c:m;string id=c.assetId??m.id;
    if(!Regex.IsMatch(id,@"^[a-z0-9_-]+$"))throw new Exception(id);
    int W=b.frameWidth,H=b.frameHeight,x=b.screenX,y=b.screenY,w=b.screenWidth,h=b.screenHeight;
    float t=Math.Min(Math.Min(x,W-x-w),Math.Min(y,H-y-h));float u=w/1206f;
    bool phone=m.id.StartsWith("iphone"),old=phone&&h<1.93*w;
    bool notch=phone&&!old&&Regex.IsMatch(m.id,@"^iphone-(x|11|12|13|14$|14-plus|16e|17e)");
    float rad=old?5*u:phone?198*u:53*u;
    using(var bmp=new Bitmap(W,H,PixelFormat.Format32bppArgb))
    using(var g=Graphics.FromImage(bmp))
    using(var metal=new LinearGradientBrush(new Point(0,0),new Point(W,0),color,Color.White)){
      g.SmoothingMode=SmoothingMode.AntiAlias;
      var light=ControlPaintLight(color);
      metal.InterpolationColors=new ColorBlend{Positions=new float[]{0,.018f,.028f,.13f,.56f,.93f,.972f,.982f,1},Colors=new Color[]{Color.Black,light,color,light,color,light,color,light,Color.Black}};
      for(int mask=0;mask<2;mask++){
        bool a=mask==0;g.Clear(a?Color.Transparent:Color.Black);
        if(a){
          float R=old?150*u:rad+t;
          if(phone){
            foreach(float q in new float[]{.21f,.31f,.395f})Fill(g,metal,2,H*q,x,.064f*H,8*u);
            Fill(g,metal,W-x-2,.32f*H,x,.108f*H,8*u);
          }
          Fill(g,metal,t*.26f,t*.12f,W-t*.52f,H-t*.24f,R);
          Fill(g,Brushes.Black,t*.51f,t*.38f,W-t*1.02f,H-t*.76f,R-t*.25f);
          if(old) {
            g.FillEllipse(metal,W/2-y*.31f,H-y*.81f,y*.62f,y*.62f);
            g.FillEllipse(Brushes.Black,W/2-y*.285f,H-y*.785f,y*.57f,y*.57f);
            Fill(g,Brushes.DimGray,W*.42f,y*.46f,W*.16f,y*.06f,y*.03f);
          }
        }
        g.CompositingMode=CompositingMode.SourceCopy;
        Fill(g,a?Brushes.Transparent:Brushes.White,x,y,w,h,rad);
        g.CompositingMode=CompositingMode.SourceOver;
        if(phone&&!old){
          float iw=w*(notch?.46f:.31f),ih=w*(notch?.098f:.091f),iy=y+(notch?-ih*.42f:w*.031f);
          Fill(g,Brushes.Black,W/2-iw/2,iy,iw,notch?ih*1.42f:ih,ih/2);
          if(a){
            float cx=W/2+iw/2-ih*.52f,cy=iy+ih*(notch?.91f:.5f);
            using(var ink=new SolidBrush(Color.FromArgb(15,17,29)))g.FillEllipse(ink,cx-ih*.28f,cy-ih*.28f,ih*.56f,ih*.56f);
            using(var lens=new SolidBrush(Color.FromArgb(44,54,96)))g.FillEllipse(lens,cx-ih*.1f,cy-ih*.1f,ih*.2f,ih*.2f);
          }
        }
        bmp.Save(Path.Combine(dir,id+(a?"":"-screen")+".png"),ImageFormat.Png);
      }
    }
 }
 static Color ControlPaintLight(Color c){return Color.FromArgb((c.R+255)/2,(c.G+255)/2,(c.B+255)/2);}
 static void Main(string[] args){
   string dir=args[0];Directory.CreateDirectory(dir);
   var catalog=new JavaScriptSerializer().Deserialize<Catalog>(File.ReadAllText(Path.Combine(dir,"apple-device-frames.json")));
   var palette=new Dictionary<string,Color>();
   foreach(Match a in Regex.Matches(File.ReadAllText(args[1]),"\\{\"([a-z0-9-]+)\",new\\[\\]\\{\"[^\"]+\",\"(#[A-F0-9]+)\""))palette[a.Groups[1].Value]=ColorTranslator.FromHtml(a.Groups[2].Value);
   if(palette.Count<35)throw new Exception("Missing swatches");
   var jobs=new List<Action>();
   foreach(var parent in catalog.frames){
     var models=new List<Model>{parent};if(parent.displayModes!=null)models.AddRange(parent.displayModes);
     foreach(var m in models)foreach(var c in m.colors!=null&&m.colors.Length>0?m.colors:new[]{new Model{id=m.defaultColorId,assetId=m.id}}){
       var color=palette.ContainsKey(c.id??"")?palette[c.id]:Color.SlateGray;
       jobs.Add(()=>Draw(dir,m,c,color));
     }
   }
   Parallel.ForEach(jobs,new ParallelOptions{MaxDegreeOfParallelism=5},job=>job());
   Console.WriteLine(jobs.Count+" drawings");
 }
}
