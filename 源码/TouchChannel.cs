using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;

namespace DroidDesk {
internal sealed class TouchChannel : IDisposable {
    [DllImport("DeskMedia.dll")] static extern int InjectDeskFrame([In] int[] values,int count);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags,int x,int y,int data,UIntPtr extra);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int n);
    readonly object gate=new object();
    readonly int sw,sh,w,h;
    struct Point { public int x,y,p,dx,dy; }
    SortedDictionary<int,Point> old=new SortedDictionary<int,Point>();
    readonly HashSet<int> bars=new HashSet<int>();
    readonly HashSet<int> buttons=new HashSet<int>();
    readonly int[] buffer=new int[20*7];
    readonly Func<int[],int,int> inject;
    readonly Timer pulse;
    bool disposed;
    public int LastError {get;private set;}
    public TouchChannel(int sw,int sh,int w,int h,Func<int[],int,int> test=null){
        this.sw=sw;this.sh=sh;this.w=w;this.h=h;inject=test??InjectDeskFrame;
        if(test==null)pulse=new Timer(Repeat,null,Timeout.Infinite,Timeout.Infinite);
    }
    void Repeat(object state){
        lock(gate){
            if(disposed||old.Count==0)return;
            if(sw!=GetSystemMetrics(0)||sh!=GetSystemMetrics(1)){Clear();return;}
            if(!Frame(old,false))Clear();
        }
    }
    void Append(int n,int id,Point v,int kind){
        int i=n*7;buffer[i]=id;buffer[i+1]=v.x;buffer[i+2]=v.y;buffer[i+3]=kind;
        buffer[i+4]=v.p;buffer[i+5]=v.dx;buffer[i+6]=v.dy;
    }
    bool Frame(SortedDictionary<int,Point> next,bool cancel){
        int n=0;
        foreach(var v in old){
            Point point;
            if(next.TryGetValue(v.Key,out point))Append(n++,v.Key,point,1);
            else Append(n++,v.Key,v.Value,cancel?3:2);
        }
        foreach(var v in next)if(!old.ContainsKey(v.Key))Append(n++,v.Key,v.Value,0);
        if(n==0)return true;
        LastError=inject(buffer,n);
        if(LastError!=0)return false;
        if(next.Count==0)pulse?.Change(Timeout.Infinite,Timeout.Infinite);
        else if(old.Count==0)pulse?.Change(30,30);
        old=next;return true;
    }
    static int Read(string s,int min,int max){
        int n;if(!int.TryParse(s,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out n)||n<min||n>max)throw new FormatException();
        return n;
    }
    public bool Process(string text){
        lock(gate){
            if(disposed)return false;
            try{
                if(text=="reset"){Clear();return true;}
                var fields=text.Split(' ');
                if(fields[0]=="mt"&&fields.Length<=11){
                    var next=new SortedDictionary<int,Point>();var seen=new HashSet<int>();
                    for(int i=1;i<fields.Length;i++){
                        var a=fields[i].Split(',');
                        if(a.Length!=6)throw new FormatException();
                        int id=Read(a[0],0,31),x=Read(a[1],0,10000),y=Read(a[2],0,10000);
                        if(!seen.Add(id))throw new FormatException();
                        if(bars.Contains(id))continue;
                        if(!StreamQuality.Point(sw,sh,w,h,ref x,ref y)){
                            if(!old.ContainsKey(id)){bars.Add(id);continue;}
                            x=Math.Min(10000,Math.Max(0,x));y=Math.Min(10000,Math.Max(0,y));
                        }
                        next[id]=new Point{x=(sw-1)*x/10000,y=(sh-1)*y/10000,p=Read(a[3],1,1024),
                            dx=Math.Max(6,Math.Min(120,Read(a[4],0,1000)*sw/10000)),
                            dy=Math.Max(6,Math.Min(120,Read(a[5],0,1000)*sh/10000))};
                    }
                    bars.IntersectWith(seen);
                    if(Frame(next,false))return true;
                    Clear();return false;
                }
                if(fields[0]=="wheel"&&fields.Length==2){
                    mouse_event(0x800,0,0,Read(fields[1],-32768,32767),UIntPtr.Zero);return true;
                }
                if(fields[0]=="btn"&&fields.Length==3){
                    int button=Read(fields[1],1,5);bool down=Read(fields[2],0,1)==1;
                    if(down?buttons.Add(button):buttons.Remove(button))Button(button,down);return true;
                }
                if(fields[0]=="rel"&&fields.Length==3){
                    mouse_event(1,Read(fields[1],-32768,32767),Read(fields[2],-32768,32767),0,UIntPtr.Zero);return true;
                }
            }catch(FormatException){}
            Clear();return false;
        }
    }
    static void Button(int b,bool down){
        uint flag=b==1?2u:b==2?32u:b==3?8u:128u;
        mouse_event(down?flag:flag*2,0,0,b>3?b-3:0,UIntPtr.Zero);
    }
    void Clear(){
        pulse?.Change(Timeout.Infinite,Timeout.Infinite);
        if(old.Count!=0)Frame(new SortedDictionary<int,Point>(),true);
        old.Clear();bars.Clear();
        foreach(int b in buttons)Button(b,false);
        buttons.Clear();
    }
    public void Reset(){lock(gate)if(!disposed)Clear();}
    public void Dispose(){lock(gate){if(disposed)return;Clear();disposed=true;pulse?.Dispose();}}
}
}
