using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Automation;
using System.Text;
using System.Security.Cryptography;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Shapes;
using Path=System.IO.Path;

namespace DroidDesk {
internal partial class Desk {
    readonly HashSet<FileManagerWindow> fixedViews=new HashSet<FileManagerWindow>();
    readonly Dictionary<string,DeviceBall> balls=new Dictionary<string,DeviceBall>();
    readonly Dictionary<string,Point> anchors=new Dictionary<string,Point>();
#if LINK_CHECK
    readonly string anchorsFile=Path.Combine(Bridge.Wifi,"test-desktop-balls.ini");
#else
    readonly string anchorsFile=Path.Combine(Bridge.Wifi,"desktop-balls.ini");
#endif
    readonly Dictionary<string,string> ballTitles=new Dictionary<string,string>();
    static string TitleFile(string key)=>Path.Combine(Bridge.Wifi,"ball-title-"+Digest(key)+".txt");
    string ShortTitle(string key,string fallback,bool persistent){
        if(!ballTitles.TryGetValue(key,out var value)){
            try{if(persistent&&File.Exists(TitleFile(key)))value=File.ReadAllText(TitleFile(key)).Trim();}catch{}
            ballTitles[key]=value??"";
        }
        if(!String.IsNullOrEmpty(value))return value;
        if(fallback.StartsWith("Android17-",StringComparison.Ordinal))return "17 · "+fallback.Substring(10);
        if(fallback=="Android17")return "安卓 17";
        if(fallback.Contains("Y700"))return "Y700";
        return fallback;
    }
    void RenameBall(string key,string name,bool saved,Action<string> apply){
        var dialog=new Window{Title="悬浮球短名称",Width=365,Owner=Window,ShowInTaskbar=false,SizeToContent=SizeToContent.Height,
            ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var body=new StackPanel{Margin=new Thickness(20)};dialog.Content=body;
        body.Children.Add(new TextBlock{Text=name,FontSize=17,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis});
        body.Children.Add(new TextBlock{Text="最多 6 个字符，留空恢复默认。"+(saved?"":"此设备仅本次生效。"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,7,0,10)});
        var edit=new TextBox{Text=ShortTitle(key,name,saved),Padding=new Thickness(8),MaxLength=6,Margin=new Thickness(0,0,0,15)};
        body.Children.Add(edit);
        var confirm=CompanionButton("保存",()=>dialog.DialogResult=true,true);confirm.IsDefault=true;body.Children.Add(confirm);
        dialog.Loaded+=(sender,e)=>{edit.Focus();edit.SelectAll();};
        if(dialog.ShowDialog()!=true)return;
        var text=edit.Text.Trim();
        if(text.Length>6)text=new string(text.Take(6).ToArray()).TrimEnd();
        if(text.Length>0&&char.IsHighSurrogate(text.Last()))text=text.Substring(0,text.Length-1);
        if(saved){Directory.CreateDirectory(Bridge.Wifi);File.WriteAllText(TitleFile(key),text,new UTF8Encoding(false));}
        ballTitles[key]=text;apply(ShortTitle(key,name,saved));
    }
    Snapshot online;
    string rowVersion;
    bool stopping;
    ClipboardLink clipboard;
    static string Digest(string id){
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(id))).Replace("-","");
    }
    static string DeviceKey(Device d)=>Digest(d.Id);
    static string DeviceName(Device d)=>d.Label+" · "+FileNames.Badge(d.Id);
    Port FindBound(Port port)=>online?.Devices.SelectMany(x=>x.Links).FirstOrDefault(x=>x.Same(port)&&x.Epoch?.Alive==true);
    Device Lookup(string key)=>online?.Devices.FirstOrDefault(d=>d.Ready&&DeviceKey(d)==key);
    Port ForBall(string key){
        var p=Lookup(key)?.Route(preferUSB);
        return p?.Epoch?.Alive==true?p:null;
    }
    void SetupCompanions(){
        try{
            if(File.Exists(anchorsFile))foreach(var line in File.ReadLines(anchorsFile)){
                var fields=line.Split('|');
                if(fields.Length==3 && fields[0].Length==64 && fields[0].All(Uri.IsHexDigit)
                   &&int.TryParse(fields[1],out var x)&&int.TryParse(fields[2],out var y))
                    anchors[fields[0]]=new Point(x,y);
            }
        }catch(IOException){Tell("无法读取悬浮球位置",true);}
        On("Companions",()=>Pane(4));
        On("ClipStop",()=>StopClip("共享已关闭"));
        On("Apple",()=>Pane(5));
        SetupApple();
        Window.Closed+=(s,e)=>{
            stopping=true;
            clipboard?.Dispose();clipboard=null;
            foreach(var b in balls.Values.ToList())b.Close();
            balls.Clear();
        };
        Btn("ClipStop").Visibility=Visibility.Collapsed;
    }
    void SaveBalls(){
        try{
            Directory.CreateDirectory(Bridge.Wifi);
            // Anonymous transports (including emulators) are intentionally session-only.
            var lines=anchors.Where(k=>Lookup(k.Key)?.Info?.Anonymous!=true && (!balls.ContainsKey(k.Key)||balls[k.Key].Persistent))
                .Select(k=>k.Key+"|"+(int)k.Value.X+"|"+(int)k.Value.Y);
            string pending=anchorsFile+".tmp";
            File.WriteAllLines(pending,lines,new UTF8Encoding(false));
            if(File.Exists(anchorsFile))File.Replace(pending,anchorsFile,null);
            else File.Move(pending,anchorsFile);
        }catch(Exception e) when(e is IOException||e is UnauthorizedAccessException){
            Tell("无法保存悬浮球位置，本次设置只在当前窗口生效",true);
        }
    }
    void SyncCompanions(Snapshot snapshot){
        if(stopping)return;
        online=snapshot;
        if(clipboard!=null && (FindBound(clipboard.Device)==null||!clipboard.Device.Same(Route)))
            StopClip("连接或目标已改变，共享已停止");
        foreach(var pair in balls.ToList()){
            var d=Lookup(pair.Key);
            if(d==null&&!pair.Value.Persistent){HideBall(pair.Key);continue;}
            pair.Value.Update(d,clipboard?.Device.Key==d?.Id&&clipboard!=null);
        }
        foreach(var pair in anchors.ToList()){
            if(!balls.ContainsKey(pair.Key)&&Lookup(pair.Key)!=null)ShowBall(pair.Key);
        }
        if(Open&&Get<ScrollViewer>("CompanionPane").IsVisible)RenderCompanions();
    }
    void ShowBall(string key){
        var d=Lookup(key);
        if(d==null||balls.ContainsKey(key))return;
        if(!anchors.TryGetValue(key,out var at)){
            var area=SystemParameters.WorkArea;
            at=new Point(area.Right-94,area.Top+86);
            for(int i=0;i<anchors.Count+1;i++){
                if(!anchors.Values.Any(p=>Math.Abs(p.X-at.X)<82&&Math.Abs(p.Y-at.Y)<82))break;
                at.Y+=85;
                if(at.Y>area.Bottom-82){at.Y=area.Top+10;at.X-=86;}
            }
        }
        var ball=new DeviceBall(!d.Info.Anonymous,at,
            p=>{if(balls.ContainsKey(key)){anchors[key]=p;SaveBalls();}},
            ()=>{var p=ForBall(key);if(p==null){ShowCompanions();return;}Mirror(pinned:p);},
            paths=>BallSend(key,paths),ShowCompanions,()=>HideBall(key));
        ball.ShortName=ShortTitle(key,d.Label,!d.Info.Anonymous);
        balls[key]=ball;
        ball.Update(d,clipboard?.Device.Key==d.Id);
#if LINK_CHECK
        ball.Opacity=0;ball.Left=-11000;
#endif
        ball.Show();
        anchors[key]=new Point(ball.Left,ball.Top);SaveBalls();RenderCompanions();
    }
    void HideBall(string key){
        anchors.Remove(key);
        if(balls.TryGetValue(key,out var b)){balls.Remove(key);b.Close();}
        SaveBalls();RenderCompanions();
    }
    void ShowCompanions(){
        if(Window.WindowState==WindowState.Minimized)Window.WindowState=WindowState.Normal;
        Window.Activate();Pane(4);
    }
    async void BallSend(string key,string[] paths){
        var port=ForBall(key);
        try{
            if(port==null)throw new IOException("设备已离线，请重新连接");
            if(paths==null){
                var dialog=new Microsoft.Win32.OpenFileDialog{Multiselect=true,Title="发送到 "+port.Info.Name+" / Download"};
                if(dialog.ShowDialog(balls[key])!=true)return;
                paths=dialog.FileNames;
            }
            await SendFromBall(key,port,paths);
        }catch(Exception e){
            if(!stopping)MessageBox.Show(Window,e.GetBaseException().Message,"悬浮球 · 发送文件",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
    }
    async Task<FileManagerWindow> SendFromBall(string key,Port port,string[] paths){
            if(paths.Length==0||paths.Any(p=>!Path.IsPathRooted(p)||(!File.Exists(p)&&!Directory.Exists(p))))
                throw new IOException("请拖入本地文件或文件夹");
            if(FindBound(port)==null||!port.Same(ForBall(key)))throw new IOException("设备连接已改变，请重新发送");
            const string download=AdbFileEndpoint.Storage+"/Download";
            var view=fixedViews.FirstOrDefault(v=>v.Active&&v.Bound.Same(port)&&v.Right.Current==download&&v.Right.Ready);
            if(Window.WindowState==WindowState.Minimized)Window.WindowState=WindowState.Normal;
            if(view==null){
                view=new FileManagerWindow(Window,port,()=>ForBall(key),null,download);
                view.Observe(port,online);browsers.Add(view);fixedViews.Add(view);
                view.Window.Closed+=(s,e)=>{browsers.Remove(view);fixedViews.Remove(view);};
                #if LINK_CHECK
                view.Window.ShowActivated=false;view.Window.ShowInTaskbar=false;
                view.Window.WindowStartupLocation=WindowStartupLocation.Manual;
                view.Window.Left=-11000;view.Window.Opacity=0;
#endif
                view.Window.Show();
            }
            if(view.Window.WindowState==WindowState.Minimized)view.Window.WindowState=WindowState.Normal;
#if !LINK_CHECK
            view.Window.Activate();
#endif
            for(int i=0;i<200 && view.Active&&!view.Right.Ready;i++)await Task.Delay(50);
            if(!view.Active||FindBound(port)==null||!view.Bound.Same(port)||!view.Right.Ready||view.Right.Current!=download)
                throw new IOException("目标目录不可用或连接已改变，未发送");
            view.Get<ComboBox>("Policy").SelectedIndex=(int)Conflict.KeepBoth;
            view.Get<Button>("ConflictButton").Content="同名保留两份  ▾";
            view.Copy(view.Left,paths.Select(f=>new Entry{Path=f}),view.Right,download);
            return view;
    }
    Button CompanionButton(string title,Action action,bool primary=false){
        var b=new Button{Content=title,Style=(Style)Window.Resources[primary?"Primary":"Soft"],Height=34,
            VerticalAlignment=VerticalAlignment.Center,Padding=new Thickness(10,0,10,0),Margin=new Thickness(6,0,0,0)};
        b.Click+=(s,e)=>{try{action();}catch(Exception ex){Tell(ex.GetBaseException().Message,true);}};
        return b;
    }
    void RenderCompanions(){
        var panel=Get<StackPanel>("CompanionRows");
        var connected=(online?.Devices??new List<Device>()).Where(d=>d.Ready).ToList();
        var stamp=string.Join("/",connected.Select(d=>DeviceKey(d)+d.Label+d.Info.Level+d.Info.Charge+d.Route(preferUSB)?.Transport))
            +string.Join("/",anchors.Keys)+clipboard?.Device.Key+AppleSignature+string.Join("/",iosList.Values.Select(x=>(x.Ball!=null).ToString()+x.Level));
        if(rowVersion==stamp)return;
        rowVersion=stamp;
        panel.Children.Clear();
        foreach(var key in connected.Select(DeviceKey).Concat(anchors.Keys).Distinct().ToArray()){
            var d=Lookup(key);bool pinned=anchors.ContainsKey(key);
            var row=new DockPanel();
            var toggle=CompanionButton(pinned?"隐藏球":"显示球",()=>{if(pinned)HideBall(key);else ShowBall(key);},!pinned);
            AutomationProperties.SetName(toggle,(string)toggle.Content+" "+(d==null?key.Substring(0,4):DeviceName(d)));
            DockPanel.SetDock(toggle,Dock.Right);row.Children.Add(toggle);
            if(d!=null){
                var item=d.Route(preferUSB);bool active=clipboard?.Device.Key==item.Key;
                var button=CompanionButton(active?"停止共享":"共享剪贴板",()=>{if(active)StopClip("共享已关闭");else StartClip(key);});
                AutomationProperties.SetName(button,(string)button.Content+" "+DeviceName(d));
                DockPanel.SetDock(button,Dock.Right);row.Children.Add(button);
            }
            if(d!=null&&pinned){
                var rename=CompanionButton("改名",()=>RenameBall(key,d.Label,!d.Info.Anonymous,title=>{
                    if(balls.TryGetValue(key,out var shown)){shown.ShortName=title;shown.Update(d,clipboard?.Device.Key==d.Id);}
                }));
                DockPanel.SetDock(rename,Dock.Right);row.Children.Add(rename);
            }
            var labels=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
            string label=d==null?(balls.TryGetValue(key,out var b)?b.Caption:"离线设备 · "+key.Substring(0,4)):DeviceName(d);
            labels.Children.Add(new TextBlock{Text=label,TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=label,FontSize=14,FontWeight=FontWeights.SemiBold});
            labels.Children.Add(new TextBlock{Text=d==null?"已离线":RouteName(d.Route(preferUSB))+"  ·  "+DeviceBall.Power(d)
                +(d.Info.Anonymous?"  ·  仅本次":""),FontSize=12,Margin=new Thickness(0,3,0,0),Foreground=Color("#526989")});
            row.Children.Add(labels);
            panel.Children.Add(new Border{Child=row,Padding=new Thickness(12),Background=Color("#F1F5FD"),CornerRadius=new CornerRadius(12),Margin=new Thickness(0,0,0,8)});
        }
        foreach(var appleItem in iosList.Values){
            var line=new DockPanel();
            var ball=CompanionButton(appleItem.Ball==null?"显示球":"隐藏球",()=>ToggleAppleBall(appleItem),appleItem.Ball==null);
            var open=CompanionButton("管理设备",()=>SelectApple(appleItem));
            DockPanel.SetDock(ball,Dock.Right);DockPanel.SetDock(open,Dock.Right);line.Children.Add(ball);line.Children.Add(open);
            if(appleItem.Ball!=null){
                var rename=CompanionButton("改名",()=>RenameBall(appleItem.Key,appleItem.Label,true,title=>{
                    if(appleItem.Ball!=null){appleItem.Ball.ShortName=title;appleItem.Ball.UpdateApple(appleItem.Label,appleItem.Level,appleItem.Input?.Ready==true);}
                }));
                DockPanel.SetDock(rename,Dock.Right);line.Children.Add(rename);
            }
            line.Children.Add(new TextBlock{Text=appleItem.Label+"  ·  "+appleItem.Link,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center});
            panel.Children.Add(new Border{Child=line,Padding=new Thickness(12),Background=Color("#F1F5FD"),CornerRadius=new CornerRadius(12),Margin=new Thickness(0,0,0,8)});
        }
        if(panel.Children.Count==0)panel.Children.Add(new TextBlock{Text="请先通过 USB 或无线调试连接安卓设备。",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,14)});
    }
    void StartClip(string key){
        var d=Lookup(key);var port=ForBall(key);
        if(port==null)return;
        if(MessageBox.Show(Window,"与「"+DeviceName(d)+"」共享之后复制的文字和图片？\n内容会覆盖另一端的剪贴板，可能包含敏感信息。切换连接、关闭面板或手动停止即可结束。",
            "仅本次共享",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        if(FindBound(port)==null||!port.Same(ForBall(key)))return;
        StopClip("正在切换共享设备");
        if(selected!=d.Id){selected=d.Id;Draw();}
        clipboard=new ClipboardLink(Window,port,(link,note,ended)=>{
            if(clipboard!=link||stopping)return;
            if(ended)StopClip(note);
            else Set("ClipStatus",DeviceName(d)+"  ·  "+note);
        });
        Set("ClipStatus","正在连接 "+DeviceName(d));
        Set("CompanionLabel","剪贴板共享中");
        Show("ClipStop",true);SyncCompanions(online);
        clipboard?.Start();
    }
    void StopClip(string note){
        var old=clipboard;clipboard=null;old?.Dispose();
        Show("ClipStop",false);Set("ClipStatus",note);Set("CompanionLabel","悬浮球与剪贴板");
        if(!stopping)RenderCompanions();
    }
}

// Independent, topmost utility window. It must remain usable with the main panel minimized.
internal sealed class DeviceBall:Window {
    readonly TextBlock percent=new TextBlock{FontWeight=FontWeights.Bold,FontSize=16,HorizontalAlignment=HorizontalAlignment.Center,Foreground=Brushes.White};
    readonly TextBlock label=new TextBlock{FontSize=11,MaxWidth=83,HorizontalAlignment=HorizontalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
    readonly Ellipse ring=new Ellipse{Margin=new Thickness(5),StrokeThickness=3,RenderTransformOrigin=new Point(.5,.5),RenderTransform=new RotateTransform(-90)};
    readonly Border body;
    readonly MenuItem send,cast;
    readonly Action<Point> save;
    Point start;
    bool clickable,dragging;
    public readonly bool Persistent;
    internal string ShortName;
    public string Caption{get;private set;}
    public static string Power(Device d)=>d.Info.Level<0?"电量未知":(d.Info.Charge==2?"充电 ":"")+d.Info.Level+"%";
    public DeviceBall(bool persistent,Point anchor,Action<Point> moved,Action mirror,Action<string[]> files,Action manage,Action hide){
        save=moved;Persistent=persistent;
        WindowStyle=WindowStyle.None;AllowsTransparency=true;ResizeMode=ResizeMode.NoResize;
        Background=Brushes.Transparent;Topmost=true;ShowInTaskbar=false;ShowActivated=false;
        Width=Height=78;WindowStartupLocation=WindowStartupLocation.Manual;
        FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI");
        var grid=new Grid();
        body=new Border{Background=Brush("#152B4F"),CornerRadius=new CornerRadius(38),BorderThickness=new Thickness(1),BorderBrush=Brush("#617BA7"),Margin=new Thickness(1)};
        grid.Children.Add(body);grid.Children.Add(new Ellipse{Margin=new Thickness(5),StrokeThickness=3,Stroke=Brush("#344C72")});
        grid.Children.Add(ring);
        var text=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,0,2)};
        text.Children.Add(percent);text.Children.Add(new Viewbox{Child=label,Width=52,Height=16,StretchDirection=StretchDirection.DownOnly});grid.Children.Add(text);Content=grid;
        ContextMenu=new ContextMenu();
        MenuItem Item(string name,Action action){
            var item=new MenuItem{Header=name,Padding=new Thickness(8,6,8,6)};
            item.Click+=(s,e)=>InvokeSafe(action);ContextMenu.Items.Add(item);return item;
        }
        cast=Item("一键投屏",mirror);send=Item("发送文件…",()=>files(null));
        Item("悬浮球与剪贴板",manage);Item("隐藏这个球",hide);
        MouseLeftButtonDown+=(s,e)=>{start=e.GetPosition(this);dragging=CaptureMouse();};
        MouseMove+=(s,e)=>{
            if(!dragging||e.LeftButton!=MouseButtonState.Pressed)return;
            var dist=e.GetPosition(this)-start;
            if(Math.Abs(dist.X)<SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(dist.Y)<SystemParameters.MinimumVerticalDragDistance)return;
            dragging=false;ReleaseMouseCapture();
            try{DragMove();}catch(InvalidOperationException){}
            Clamp(new Point(Left,Top));save(new Point(Left,Top));
        };
        MouseLeftButtonUp+=(s,e)=>{if(!dragging)return;dragging=false;ReleaseMouseCapture();InvokeSafe(mirror);};
        LostMouseCapture+=(s,e)=>dragging=false;
        KeyDown+=(s,e)=>{if(e.Key==Key.Enter)InvokeSafe(mirror);else if(e.Key==Key.Escape)manage();};
        AllowDrop=true;
        DragOver+=(s,e)=>{
            var can=clickable&&e.Data.GetDataPresent(DataFormats.FileDrop);
            e.Effects=can?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;
            if(can)body.Background=Brush("#1957CC");
        };
        DragLeave+=(s,e)=>body.Background=Brush("#152B4F");
        Drop+=(s,e)=>{
            body.Background=Brush("#152B4F");e.Handled=true;e.Effects=DragDropEffects.None;
            if(clickable&&e.Data.GetData(DataFormats.FileDrop) is string[] paths&&paths.Length>0){
                e.Effects=DragDropEffects.Copy;
                Dispatcher.BeginInvoke(new Action(()=>{if(IsVisible)files(paths);}));
            }
        };
        Clamp(anchor);
    }
    static Brush Brush(string hex){var b=(SolidColorBrush)new BrushConverter().ConvertFromString(hex);b.Freeze();return b;}
    void InvokeSafe(Action fn){try{fn();}catch(Exception ex){MessageBox.Show(this,ex.GetBaseException().Message,ProductInfo.Name);}}
    void Clamp(Point at){
        var s=SystemParameters.WorkArea;
        Left=Math.Max(s.Left,Math.Min(s.Right-Width,at.X));Top=Math.Max(s.Top,Math.Min(s.Bottom-Height,at.Y));
    }
    internal void UpdateApple(string name,int level,bool controlled){
        Caption=name;clickable=cast.IsEnabled=send.IsEnabled=true;
        label.Text=ShortName??name;label.Foreground=Brush(controlled?"#54E6C6":"#C3D7FF");
        Title=ProductInfo.Name+" · "+name;ToolTip=name+"  ·  "+(level>=0?level+"%":"电量待获取")+"\n单击投屏 · 右键管理";
        Cursor=Cursors.Hand;percent.Text=level<0?"iOS":level+"%";ring.Stroke=Brush(level>=0&&level<20?"#FFAD63":"#67DCBF");
        double length=Math.PI*65/3;
        ring.StrokeDashArray=new DoubleCollection{level<0?length:length*level/100,120};
    }
    internal void Update(Device d,bool shared){
        clickable=send.IsEnabled=cast.IsEnabled=d!=null;
        if(d!=null){
            Caption=d.Label+" · "+FileNames.Badge(d.Id);
            label.Text=ShortName??d.Label;
        }
        Title=ProductInfo.Name+" · "+Caption;
        ToolTip=Caption+"\n"+(d==null?"已离线，单击管理":Power(d)+(shared?" · 正在共享剪贴板":"")+"\n单击投屏 · 拖入文件发送 · 右键管理");
        AutomationProperties.SetName(this,Title+" "+(d==null?"已离线":Power(d)));
        Cursor=Cursors.Hand;
        var n=d==null?-1:Math.Min(100,d.Info.Level);
        percent.Text=d==null?"离线":n<0?"—":n+"%";
        label.Foreground=Brush(shared?"#5CFFCF":"#C3D7FF");
        var length=Math.PI*65/3;
        ring.Stroke=Brush(d==null?"#70829D":d.Info.Charge==2?"#49E2AC":n<=20?"#FFAD63":"#5EADFF");
        ring.StrokeDashArray=new DoubleCollection{length*Math.Max(0,n)/100,120};
    }
}
}
