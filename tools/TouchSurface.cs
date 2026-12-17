// Diagnostic destination for real, distinct WM_POINTER touch contacts.
using System;
using System.Collections.Generic;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using System.Runtime.InteropServices;
class TouchSurface : Form {
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] static extern bool GetPointerType(uint id, out uint type);
    readonly Dictionary<int,Point> active=new Dictionary<int,Point>();
    readonly string trace;
    readonly DateTime start=DateTime.UtcNow;
    int peak,frames;
    TouchSurface(string path) {
        trace=path;FormBorderStyle=FormBorderStyle.None;TopMost=true;DoubleBuffered=true;
        BackColor=Color.FromArgb(16,37,66);Bounds=Screen.PrimaryScreen.Bounds;
        StartPosition=FormStartPosition.Manual;KeyPreview=true;
        KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Escape)Close();};
        var timer=new Timer{Interval=16};timer.Tick+=(s,e)=>{
            if((DateTime.UtcNow-start).TotalSeconds>210){Close();return;}
            var area=Screen.PrimaryScreen.Bounds;
            if(Bounds!=area)Bounds=area;
            frames++;Invalidate();
        };timer.Start();
        Shown+=(s,e)=>{Activate();File.WriteAllText(trace,Width+"x"+Height+"\n");};
        SizeChanged+=(s,e)=>{File.AppendAllText(trace,"surface "+Width+"x"+Height+"\n");};
    }
    protected override void WndProc(ref Message m){
        if(m.Msg>=0x245&&m.Msg<=0x247){
            int id=m.WParam.ToInt32()&65535;uint type;
            if(GetPointerType((uint)id,out type)&&type==2){
                long lp=m.LParam.ToInt64();
                var p=PointToClient(new Point((short)lp,(short)(lp>>16)));
                if(m.Msg==0x247)active.Remove(id);else active[id]=p;
                peak=Math.Max(peak,active.Count);
                File.AppendAllText(trace,String.Format("{0} {1} {2} {3} {4} {5}\n",Environment.TickCount,
                    m.Msg==0x246?"down":m.Msg==0x247?"up":"move",id,p.X,p.Y,active.Count));
                m.Result=IntPtr.Zero;return;
            }
        }
        base.WndProc(ref m);
    }
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;
        using(var pen=new Pen(Color.FromArgb(44,73,114),2))
        using(var font=new Font("Segoe UI",36,FontStyle.Bold))
        using(var small=new Font("Segoe UI",24)){
            for(int i=0;i<Width;i+=100)g.DrawLine(pen,i,0,i,Height);
            for(int i=0;i<Height;i+=100)g.DrawLine(pen,0,i,Width,i);
            g.DrawString("AndroidDesk    /    INPUT TEST",font,Brushes.White,70,60);
            g.DrawString("Windows    "+Width+" × "+Height+"    /    WM_POINTER     "+active.Count+" active     "+peak+" peak",small,Brushes.LightSkyBlue,72,155);
            g.FillEllipse(Brushes.CornflowerBlue,Width/2-10,Height/2-10,20,20);
            g.FillRectangle(Brushes.DeepSkyBlue,70,Height-95,(frames*9)%(Width-140),9);
            foreach(var pair in active)g.FillEllipse(Brushes.Aquamarine,pair.Value.X-44,pair.Value.Y-44,88,88);
        }
    }
    [STAThread]static void Main(string[] args){SetProcessDPIAware();Application.Run(new TouchSurface(args[0]));}
}
