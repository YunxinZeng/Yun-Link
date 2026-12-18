// Yun Link iOS projection. All video data is decoded by the Mirract Core API.
// Display and hit testing share the selected model's physical viewport and screen mask.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DroidDesk {
internal sealed class AppleVideo:Window {
    const string Core="iPhoneMirror.Core.dll";
    [StructLayout(LayoutKind.Sequential)]
    struct FrameInfo {public uint Size,Version,Width,Height,Stride,Format;public long Timestamp;}
    [DllImport(Core,CallingConvention=CallingConvention.Cdecl)]static extern int im_session_get_latest_video_timestamp(ulong session,out long timestamp);
    [DllImport(Core,CallingConvention=CallingConvention.Cdecl)]static extern int im_session_copy_latest_video_frame_with_orientation(ulong session,ref FrameInfo info,byte[] bytes,ref uint count,uint w,uint h,out int orientation);
    [DllImport(@"Screen control miracast\LinkDesk.NR.dll",CallingConvention=CallingConvention.Cdecl)]
    static extern int DeskNrFrame(int w,int h,byte[] bgra,int stride,IntPtr u,int us,IntPtr v,int vs,int type,int full,byte[] result,int pitch);
    [DllImport(@"Screen control miracast\LinkDesk.NR.dll",CallingConvention=CallingConvention.Cdecl)]
    static extern void DeskNrStop();
    static readonly object nrUsersGate=new object();
    static int nrUsers;
    readonly Canvas body=new Canvas{Background=Brushes.Transparent};
    readonly Image screen=new Image{Stretch=Stretch.Fill};
    readonly Image shell=new Image{Stretch=Stretch.Fill,IsHitTestVisible=false};
    readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(500)};
    readonly TextBlock info=new TextBlock{Foreground=Brushes.White,FontSize=13,Text="正在等待画面…",TextWrapping=TextWrapping.Wrap};
    readonly Border badge=new Border{CornerRadius=new CornerRadius(12),Background=new SolidColorBrush(Color.FromArgb(222,20,35,62)),
        VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center,Padding=new Thickness(14,9,14,9),IsHitTestVisible=false,MaxWidth=270};
    readonly Action<string> error;
    readonly Action management;
    readonly Func<AppleInput> controller;
    internal readonly bool Wireless;
    internal ulong Session {get;private set;}
    internal string Metrics{get;private set;}="等待画面";
    internal int Presented{get;private set;}
    internal bool ShowStats;
    public AppleFrame Frame{get;private set;}
    WriteableBitmap current;
    volatile bool finished;
    volatile int nrCode;
    readonly bool neural;
    int turns,sw=0,sh=0;
    double size;
    bool down;
    Point last;
    long lastMove;
    string device;
    DateTime noticeUntil;
    readonly Stopwatch clock=Stopwatch.StartNew();
    long lastStamp;
    int lastCount;
    double actual;
    public AppleVideo(string name,ulong session,bool wireless,Action<string> fail,Action manage,Func<AppleInput> input,bool nr){
        device=name;error=fail;management=manage;controller=input;neural=nr;
        Session=session;Wireless=wireless;Title=ProductInfo.Name+" · "+name;
        WindowStyle=WindowStyle.None;AllowsTransparency=true;ResizeMode=ResizeMode.NoResize;Background=Brushes.Transparent;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        size=Math.Min(SystemParameters.WorkArea.Height*.85,950);Width=size*.49;Height=size;
        badge.Child=info;
        var root=new Grid();
        body.Children.Add(screen);body.Children.Add(shell);
        root.Children.Add(new Viewbox{Child=body,Stretch=Stretch.Fill});root.Children.Add(badge);Content=root;
        RenderOptions.SetBitmapScalingMode(screen,BitmapScalingMode.Linear);
        RenderOptions.SetBitmapScalingMode(shell,BitmapScalingMode.HighQuality);
        var menu=new ContextMenu();ContextMenu=menu;
        MenuItem Item(string title,Action action){
            var button=new MenuItem{Header=title,Padding=new Thickness(8,6,8,6)};
            button.Click+=(s,e)=>action();menu.Items.Add(button);return button;
        }
        Item("管理设备与机身颜色",management);
        var ctrl=Item("键鼠控制",()=>{var i=controller();if(i?.Ready==true){i.Dispose();Notify("键鼠控制已关闭");}else management();});
        Item("显示 / 隐藏统计",()=>{ShowStats=!ShowStats;UpdateBadge();});
        Item("放大   Ctrl + 滚轮",()=>Scale(1.12));Item("缩小",()=>Scale(1/1.12));
        Item("适合屏幕",()=>{size=SystemParameters.WorkArea.Height*.9;Fit();});
        var pin=Item("始终置顶",()=>Topmost=!Topmost);
        Item("最小化",()=>WindowState=WindowState.Minimized);
        Item("结束投屏   Alt + F4",Close);
        menu.Opened+=(s,e)=>{ReleaseInput();pin.IsChecked=Topmost;ctrl.Header=controller()?.Ready==true?"停止键鼠控制":"设置键鼠控制";};
        MouseLeftButtonDown+=Press;
        MouseMove+=(s,e)=>{
            if(!down)return;
            if(e.LeftButton!=MouseButtonState.Pressed){Lift();return;}
            long now=clock.ElapsedMilliseconds;if(now-lastMove<7)return;
            lastMove=now;last=Position(e.GetPosition(screen));controller()?.Touch("move",last.X,last.Y);
        };
        MouseLeftButtonUp+=(s,e)=>{if(down)last=Position(e.GetPosition(screen));Lift();};
        LostMouseCapture+=(s,e)=>Lift();
        MouseWheel+=Wheel;
        PreviewKeyDown+=(s,e)=>KeyReport(e,true);
        PreviewKeyUp+=(s,e)=>KeyReport(e,false);
        PreviewTextInput+=async(s,e)=>{
            var i=controller();
            if(i?.Ready!=true||!IsActive||string.IsNullOrEmpty(e.Text)||!e.Text.Any(c=>c>=128))return;
            e.Handled=true;
            try{await i.Clip("paste_text",e.Text);}catch{Notify("当前设备未允许粘贴文字");}
        };
        Deactivated+=(s,e)=>ReleaseInput();
        Loaded+=(s,e)=>{
            Focus();timer.Start();
            var id=Session;
            Task.Run(()=>RenderFrames(id));
        };
        timer.Tick+=(s,e)=>{
            var sample=new AppleCore.Status{Size=(uint)Marshal.SizeOf(typeof(AppleCore.Status))};
            int rc=AppleCore.im_session_get_status(Session,ref sample);
            if(rc!=0||sample.State==7||sample.State==6){
                error(rc!=0||sample.State==7?"采集失败，请检查设备授权和连接 ("+sample.Stage+"/"+sample.Code+")":"设备已停止投屏");
                Close();return;
            }
            var now=clock.ElapsedMilliseconds;
            if(now-lastStamp>=1000){actual=(Presented-lastCount)*1000.0/(now-lastStamp);lastCount=Presented;lastStamp=now;}
            Metrics=sw==0?"等待首帧":sw+" × "+sh+"   ·   "+actual.ToString("0.0")+" fps"+(neural?(nrCode==1?"   ·   DLSS-NR":nrCode==0?"   ·   正在初始化增强":"   ·   原画，NR 错误 "+nrCode):"");
            UpdateBadge();
        };
        Closing+=(s,e)=>Release();
    }
    internal void SaveShot(){
        if(current==null)throw new IOException("尚无画面");
        Directory.CreateDirectory(Bridge.Saved);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(current));
        using(var file=new FileStream(Path.Combine(Bridge.Saved,ProductInfo.Name+"-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+".png"),FileMode.CreateNew))encoder.Save(file);
    }
    internal void Notify(string message){
        noticeUntil=DateTime.UtcNow.AddSeconds(2.8);info.Text=message;badge.Visibility=Visibility.Visible;
    }
    void UpdateBadge(){
        if(DateTime.UtcNow<noticeUntil)return;
        info.Text=Metrics;badge.Visibility=sw==0||ShowStats?Visibility.Visible:Visibility.Collapsed;
    }
    async Task RenderFrames(ulong id){
        if(neural)lock(nrUsersGate)nrUsers++;
        long previous=long.MinValue;
        byte[] bytes=new byte[0],enhanced=null;
        try{
            while(!finished){
                if(im_session_get_latest_video_timestamp(id,out long timestamp)!=0||timestamp==previous){
                    await Task.Delay(4).ConfigureAwait(false);continue;
                }
                var f=new FrameInfo{Size=(uint)Marshal.SizeOf(typeof(FrameInfo))};
                uint n=(uint)bytes.Length;int orientation;
                int rc=im_session_copy_latest_video_frame_with_orientation(id,ref f,bytes,ref n,0,0,out orientation);
                if(rc==-3&&n>0&&n<=64*1024*1024){bytes=new byte[n];continue;}
                if(rc!=0||f.Width<1||f.Height<1||f.Stride!=4*f.Width||n!=(long)f.Stride*f.Height||n>bytes.Length){
                    await Task.Delay(12).ConfigureAwait(false);continue;
                }
                previous=f.Timestamp;
                byte[] output=bytes;
                if(neural&&(nrCode==0||nrCode==1)){
                    if(enhanced==null||enhanced.Length<bytes.Length)enhanced=new byte[bytes.Length];
                    try{
                        nrCode=DeskNrFrame((int)f.Width,(int)f.Height,bytes,(int)f.Stride,IntPtr.Zero,0,IntPtr.Zero,0,2,1,enhanced,(int)f.Stride);
                    }catch{nrCode=-91;}
                    if(nrCode==1)output=enhanced;
                }
                if(finished||Dispatcher.HasShutdownStarted)return;
                await Dispatcher.InvokeAsync(()=>{if(!finished)Paint(output,(int)f.Width,(int)f.Height,orientation);},DispatcherPriority.Render);
            }
        }catch(Exception){
            if(!finished&&!Dispatcher.HasShutdownStarted)_=Dispatcher.BeginInvoke(new Action(()=>{if(!finished){error("显示设备画面失败，请重新打开投屏。");Close();}}));
        }
        finally{
            if(neural)lock(nrUsersGate){
                if(--nrUsers==0)try{DeskNrStop();}catch(DllNotFoundException){}catch(EntryPointNotFoundException){}
            }
        }
    }
    internal void Paint(byte[] pixels,int width,int height,int orientation){
        int q=orientation>=0&&orientation<4&&((orientation%2==1)==(width>height))?orientation:(width>height?1:0);
        if(width!=sw||height!=sh||turns!=q||current==null){
            ReleaseInput();sw=width;sh=height;turns=q;
            current=new WriteableBitmap(sw,sh,96,96,PixelFormats.Bgr32,null);
            screen.Source=current;Fit();
            if(Presented==0)Notify("右键管理 · 拖动边框移动 · Ctrl + 滚轮缩放");
        }
        current.WritePixels(new Int32Rect(0,0,sw,sh),pixels,sw*4,0);Presented++;
    }
    public void SetFrame(AppleFrame frame){Frame=frame;Fit();}
    void Scale(double factor){
        size=Math.Min(Math.Max(size*factor,290),Math.Max(SystemParameters.WorkArea.Width,SystemParameters.WorkArea.Height));Fit();
    }
    void Fit(){
        var bounds=Frame?.Bounds;
        bool wide=(turns&1)!=0;
        double w=bounds?.frameWidth??(sw==0?498:Math.Min(sw,sh));
        double h=bounds?.frameHeight??(sh==0?1080:Math.Max(sw,sh));
        body.Width=wide?h:w;body.Height=wide?w:h;
        shell.Width=w;shell.Height=h;shell.Source=Frame?.Art;
        shell.LayoutTransform=new RotateTransform(90*turns);
        double x=bounds?.screenX??0,y=bounds?.screenY??0,sx=bounds?.screenWidth??w,sy=bounds?.screenHeight??h;
        for(int i=0;i<turns;i++){
            double prev=x;x=(i%2==0?h:w)-y-sy;y=prev;double tmp=sx;sx=sy;sy=tmp;
        }
        Canvas.SetLeft(screen,x);Canvas.SetTop(screen,y);screen.Width=sx;screen.Height=sy;
        screen.OpacityMask=Frame==null?null:new ImageBrush(Frame.Mask){Stretch=Stretch.Fill,RelativeTransform=new RotateTransform(turns*90,.5,.5)};
        var area=SystemParameters.WorkArea;
        double scale=Math.Min(size/Math.Max(body.Width,body.Height),Math.Min(area.Width/body.Width,area.Height/body.Height));
        double cx=Left+Width/2,cy=Top+Height/2;
        Width=Math.Round(body.Width*scale);Height=Math.Round(body.Height*scale);
        if(IsLoaded&&!double.IsNaN(cx)){
            Left=Math.Max(area.Left,Math.Min(area.Right-Width,cx-Width/2));Top=Math.Max(area.Top,Math.Min(area.Bottom-Height,cy-Height/2));
        }
    }
    Point Position(Point point)=>new Point(point.X/screen.Width,point.Y/screen.Height);
    bool Inside(Point p){
        if(p.X<0||p.Y<0||p.X>=1||p.Y>=1)return false;
        for(int i=0;i<turns;i++)p=new Point(p.Y,1-p.X);
        return Frame==null||Frame.ScreenContains(p.X,p.Y);
    }
    void Press(object sender,MouseButtonEventArgs e){
        var c=controller();var p=Position(e.GetPosition(screen));
        Activate();Focus();
        if(scrolling)return;
        if(c?.Ready==true&&sw>0&&Inside(p)&&!Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)){
            last=p;down=CaptureMouse();if(down)c.Touch("down",p.X,p.Y);
        }else if(e.ClickCount==2)management();
        else try{DragMove();}catch(InvalidOperationException){}
        e.Handled=true;
    }
    void Lift(){
        if(!down)return;
        down=false;controller()?.Touch("up",last.X,last.Y);ReleaseMouseCapture();
    }
    void ReleaseInput(){Lift();controller()?.Release();}
    bool scrolling;
    async void Wheel(object sender,MouseWheelEventArgs e){
        e.Handled=true;
        var c=controller();
        if(c?.Ready!=true||Keyboard.Modifiers.HasFlag(ModifierKeys.Control)){Scale(e.Delta>0?1.1:1/1.1);return;}
        if(scrolling||down)return;
        var pos=Position(e.GetPosition(screen));if(!Inside(pos))return;
        var y=Math.Max(.2,Math.Min(.8,pos.Y));scrolling=true;
        try{
            c.Touch("down",pos.X,y);
            for(int i=1;i<=6&&IsActive&&controller()==c&&!down;i++){
                await Task.Delay(9);if(!IsActive||controller()!=c||down)break;
                y+=Math.Sign(e.Delta)*.023;c.Touch("move",pos.X,y);
            }
        }finally{if(!down)c.Touch("up",pos.X,y);scrolling=false;}
    }
    void KeyReport(KeyEventArgs e,bool pressed){
        var k=e.Key==Key.System?e.SystemKey:e.Key;
        if(k==Key.F4&&Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))return;
        if(k==Key.F12&&pressed&&Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Shift)){
            e.Handled=true;controller()?.Release();controller()?.Dispose();Notify("键鼠控制已停止");return;
        }

        if(k==Key.F10){if(pressed&&!e.IsRepeat)management();e.Handled=true;return;}
        if(k==Key.F9){if(pressed&&!e.IsRepeat){ShowStats=!ShowStats;UpdateBadge();}e.Handled=true;return;}
        if(!IsActive||ContextMenu.IsOpen||k==Key.ImeProcessed)return;
        if(controller()?.KeyState(k,pressed)==true)e.Handled=true;
    }
    internal void Release(){
        if(finished)return;
        finished=true;timer.Stop();ReleaseInput();var id=Session;Session=0;
        if(id!=0){
            int rc=AppleCore.im_session_stop(id);AppleCore.im_session_destroy(id);
            if(rc!=0)error("请检查设备恢复状态 ("+rc+")");
        }
    }
}
}
