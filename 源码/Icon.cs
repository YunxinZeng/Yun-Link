using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
class DeskIcon {
 static GraphicsPath Box(int x,int y,int w,int h,int r) {
  var p=new GraphicsPath();int d=r*2;p.AddArc(x,y,d,d,180,90);p.AddArc(x+w-d,y,d,d,270,90);p.AddArc(x+w-d,y+h-d,d,d,0,90);p.AddArc(x,y+h-d,d,d,90,90);p.CloseFigure();return p;
 }
 static byte[] Paint(int n){
  using(var b=new Bitmap(n,n))
  using(var g=Graphics.FromImage(b))
  using(var fill=new LinearGradientBrush(new Point(0,0),new Point(245,240),Color.FromArgb(38,200,255),Color.FromArgb(47,67,232)))
  using(var p=new Pen(Color.White,12))
  using(var m=new MemoryStream()){
   g.SmoothingMode=SmoothingMode.AntiAlias; g.ScaleTransform(n/256f,n/256f);
   g.FillPath(fill,Box(5,5,246,246,59));
   g.DrawPath(p,Box(44,61,150,106,14));
   p.StartCap=p.EndCap=LineCap.Round;
   g.DrawLine(p,82,194,122,194);
   var phone=Box(139,100,71,103,14);g.FillPath(fill,phone);g.DrawPath(p,phone);
   g.FillEllipse(Brushes.White,168,180,13,13);
   b.Save(m,ImageFormat.Png);return m.ToArray();
  }
 }
 static void Main(){
   int[] sizes={16,24,32,48,64,128,256};
   using(var writer=new BinaryWriter(File.Create("Desk.ico"))){
    writer.Write((short)0);writer.Write((short)1);writer.Write((short)sizes.Length);
    var data=Array.ConvertAll(sizes,Paint);int offset=6+16*sizes.Length;
    for(int i=0;i<sizes.Length;i++){
     var n=(byte)sizes[i];writer.Write(n);writer.Write(n);writer.Write((short)0);writer.Write((short)1);writer.Write((short)32);writer.Write(data[i].Length);writer.Write(offset);
     offset+=data[i].Length;
    }
    foreach(var item in data)writer.Write(item);
   }
 }
}
