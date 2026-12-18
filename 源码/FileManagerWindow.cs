using System;
using System.IO;
using System.Linq;
using System.ComponentModel;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;

namespace DroidDesk {
internal sealed class TransferRow : INotifyPropertyChanged {
    public readonly TransferJob Job;
    public TransferRow(TransferJob job){Job=job;}
    public string Title=>(Job.From==Job.To?"":Job.From is AdbFileEndpoint?"↓ 取回  ":"↑ 发送  ")+(Job.From==Job.To?Job.Label:Job.From.Leaf(Job.Source));
    public string State=>Job.Lanes>1&&Job.State==Stage.Sending?Job.Lanes+" 路传输":Job.Status;
    public string Tone=>Job.CanRetry||Job.State>=Stage.Cancelled?"#AA463D":Job.Finished?"#007659":"#2861EE";
    long N=>Interlocked.Read(ref Job.Count);
    long Length=>Interlocked.Read(ref Job.Total);
    public double Percent=>Length>0?100.0*N/Length:Job.State==Stage.Done?100:0;
    public bool Unknown=>!Job.Finished&&(Length<0||Job.State==Stage.Checking||Job.State==Stage.Committing);
    public string Amount=>Length<0?"—":FileNames.Units(N)+" / "+FileNames.Units(Length);
    readonly Queue<KeyValuePair<double,long>> samples=new Queue<KeyValuePair<double,long>>();
    readonly Queue<double> rates=new Queue<double>();
    public double[] History=>rates.ToArray();
    double live=-1;
    bool Active=>Job.State==Stage.Sending;
    public double RateValue=>Active?live:N<=0||Job.DataClock.Elapsed.TotalSeconds<.15?-1:N/Job.DataClock.Elapsed.TotalSeconds;
    public string Rate=>RateValue<0?Job.Finished&&N>0?Job.Clock.Elapsed.TotalMilliseconds.ToString("0")+" ms":"—":FileNames.Units((long)RateValue)+"/s";
    public bool ShowElapsed=>Job.Finished&&RateValue<0;
    public string Phase=>ShowElapsed?"任务用时":Job.State==Stage.Checking?"正在校验":Active?"实时速度":Job.Finished?"平均速度":"等待传输";
    public string Context{
        get{
            double sec=Job.VerifyClock.Elapsed.TotalSeconds;
            if(Active&&live>0&&Length>N){
                var eta=(long)Math.Ceiling((Length-N)/live);
                return "预计剩余 "+(eta<60?eta+" 秒":eta/60+" 分 "+eta%60+" 秒");
            }
            if(Job.State==Stage.Checking)return "SHA-256  ·  "+sec.ToString("0.0")+" 秒";
            return sec>=.1?"校验 "+sec.ToString("0.0")+" 秒":Job.Digest.Length>0&&Job.State==Stage.Done?"SHA-256 通过":Job.Status;
        }
    }
    public void Sample(){
        double now=(double)System.Diagnostics.Stopwatch.GetTimestamp()/System.Diagnostics.Stopwatch.Frequency;
        if(!Active){samples.Clear();live=-1;return;}
        long n=N;
        if(samples.Count>0&&now-samples.Last().Key<.18)return;
        samples.Enqueue(new KeyValuePair<double,long>(now,n));
        while(samples.Count>2&&now-samples.Peek().Key>1.25)samples.Dequeue();
        var first=samples.Peek();
        if(now-first.Key<.18)return;
        live=Math.Max(0,n-first.Value)/(now-first.Key);
        if(rates.Count==32)rates.Dequeue();
        rates.Enqueue(live);
    }
    public string Summary=>(Job.Detail.Length==0?State:Job.Detail)+"    ·    "+Job.From.Leaf(Job.Source)+"    ·    "+N.ToString("N0")+" 字节"+
        (Job.Clock.Elapsed.TotalSeconds>=.01?"    ·    "+Job.Clock.Elapsed.TotalSeconds.ToString("0.0")+" 秒":"");
    public string Description=>Job.Source+"  →  "+(Job.Result.Length==0?Job.Directory:Job.Result)+"    "+N.ToString("N0")+" 字节    "+Job.Detail;
    public event PropertyChangedEventHandler PropertyChanged;
    bool final;
    public void Update(){if(final)return;Sample();final=Job.Finished;PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(""));}
}

internal sealed class FileManagerWindow {
    public Window Window {get;}
    public Port Bound {get;private set;}
    public bool Active=>!queue.Lost&&!closed;
    public bool Running=>probe!=null||!queue.Completion.IsCompleted||mounting||drive?.Busy==true;
    internal FilePane Left,Right;
    readonly LocalFileEndpoint local=new LocalFileEndpoint();
    AdbFileEndpoint remote;
    readonly Func<Port> selected;
    TransferQueue queue=new TransferQueue();
    readonly ObservableCollection<TransferRow> rows=new ObservableCollection<TransferRow>();
    readonly DispatcherTimer tick=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(240)};
    bool closed,closing,mounting,detached;
    CancellationTokenSource probe;
    Task<string> measurement;
    NativeDrive drive;
    string retained,driveMessage="";
    public bool Mounted=>drive!=null||mounting;
    ListBox Jobs=>Get<ListBox>("Jobs");
    internal T Get<T>(string id)=>(T)Window.FindName(id);
    internal static T Load<T>(string name){
        using(var resource=Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            return (T)XamlReader.Load(resource);
    }
    public FileManagerWindow(Window owner,Port port,Func<Port> current,string localPath=null,string androidPath=null){
        selected=current;
        Window=Load<Window>("Files.xaml");
        Window.Owner=owner;
        Window.Resources.MergedDictionaries.Add(owner.Resources);
        Window.MinWidth=Math.Min(Window.MinWidth,SystemParameters.WorkArea.Width);
        Window.MinHeight=Math.Min(Window.MinHeight,SystemParameters.WorkArea.Height);
        Window.Width=Math.Min(Window.Width,SystemParameters.WorkArea.Width);
        Window.Height=Math.Min(Window.Height,SystemParameters.WorkArea.Height);
        Jobs.ItemsSource=rows;
        Button("Mount",Mount);
        Button("DriveOpen",()=>{if(drive?.Letter!=null)System.Diagnostics.Process.Start("explorer.exe",drive.Letter+"\\");});
        Button("Cache",()=>System.Diagnostics.Process.Start("explorer.exe","\""+retained+"\""));
        Button("ConflictButton",()=>{
            var ctx=new ContextMenu{PlacementTarget=Get<Button>("ConflictButton"),Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
            foreach(var choice in new[]{"同名保留两份","同名跳过","询问替换本机文件"}){
                int index=ctx.Items.Count;
                var item=new MenuItem{Header=choice,IsChecked=Get<ComboBox>("Policy").SelectedIndex==index};
                item.Click+=(s,e)=>{Get<ComboBox>("Policy").SelectedIndex=index;Get<Button>("ConflictButton").Content=choice+"  ▾";};
                ctx.Items.Add(item);
            }
            ctx.IsOpen=true;
        });
        Button("TestSpeed",TestSpeed);
        Button("Stop",()=>{probe?.Cancel();foreach(var row in rows)if(!row.Job.Finished)row.Job.Stop.Cancel();if(drive!=null)Detach();});
        Button("Cancel",()=>Chosen?.Job.Stop.Cancel());
        Button("Clear",()=>{foreach(var row in rows.Where(r=>r.Job.Finished&&!r.Job.CanRetry).ToArray())rows.Remove(row);});
        Button("Retry",Retry);
        Button("Reconnect",Reconnect);
        Window.Closing+=async(s,e)=>{
            if(mounting){e.Cancel=true;return;}
            if(drive!=null&&drive.Busy){e.Cancel=true;Help("磁盘正在写回，请等待校验完成再关闭",true);return;}
            if(!Running)return;
            e.Cancel=true;
            if(closing||!Confirm("仍有文件任务。取消未完成的任务并关闭窗口？"))return;
            closing=true;
            Observe(null);
            await queue.Completion;
            if(measurement!=null)await measurement;
            await Window.Dispatcher.InvokeAsync(new Action(()=>Window.Close()));
        };
        Window.Closed+=(s,e)=>{closed=true;Detach();tick.Stop();queue.Disconnect();Left.Expire();Right.Expire();};
        Window.Loaded+=(s,e)=>{
            if(SystemParameters.ClientAreaAnimation)((Grid)Window.Content).BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(160)));
        };
        tick.Tick+=(s,e)=>Update();
        tick.Start();
        var downloads=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads");
        Start(port,localPath??(Directory.Exists(downloads)?downloads:Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),androidPath??AdbFileEndpoint.Storage);
    }
    void Start(Port port,string home,string device){
        detached=false;Bound=port;remote=new AdbFileEndpoint(port);
        queue=new TransferQueue();
        Left=new FilePane(this,local,false);Right=new FilePane(this,remote,true);
        Get<ContentControl>("Left").Content=Left.Root;
        Get<ContentControl>("Right").Content=Right.Root;
        Get<Button>("Reconnect").Visibility=Visibility.Collapsed;
        var label=port.Info.Name+"   ·   "+port.Badge;
        Get<TextBlock>("Binding").Text=port.Info.Name;
        Get<TextBlock>("Channel").Text=port.Badge;
        Get<TextBlock>("TransferLink").Text=port.Wifi?"无线 ADB":port.Emulated?"模拟器 ADB":"USB ADB";
        Get<System.Windows.Shapes.Ellipse>("Light").Fill=Brushes.Turquoise;
        Window.Title="文件管理 · "+label;
        Help("ADB 授权访问共享存储    /    拖放复制    /    右键查看更多操作");
        Left.Go(home);Right.Go(device);
        Update();
    }
    public void Observe(Port current,Snapshot network=null){
        if(closed||detached)return;
        if(!queue.Lost&&Bound.Same(current)&&Bound.Epoch?.Alive==true){
            if(network!=null){
                var link=Get<TextBlock>("TransferLink");
                var device=current.Info;
                var pc=network.WirelessMode.Split('·')[0].Trim();
                var radios=pc=="WLAN"?"":"电脑 "+pc+"  /  ";
                link.Text=current.Emulated?"模拟器 ADB":!current.Wifi?"USB ADB":
                    "无线 ADB   ·   "+radios+"设备 "+(device.Radio=="WLAN"?"制式未知":device.Radio);
                link.ToolTip=current.Wifi?"电脑无线网卡   "+network.WirelessMode+"   "+network.WirelessInfo+
                    "\n设备主链路   "+device.Radio+"   "+device.Band+
                    (device.TxMbps>0&&device.RxMbps>0?"   ↑ "+device.TxMbps+"   ↓ "+device.RxMbps+" Mbps":"")+
                    "\n以上为最近一次协商速率。传输中心显示实际文件速度，多路共用连接。":null;
            }
            return;
        }
        detached=true;
        Get<TextBlock>("TransferLink").Text="连接已停止";
        Get<TextBlock>("TransferLink").ToolTip=null;
        probe?.Cancel();
        queue.Disconnect();
        Detach();
        Get<TextBlock>("Channel").Text="已停止 · "+Bound.Badge;
        Get<System.Windows.Shapes.Ellipse>("Light").Fill=Brushes.Orange;
        Left.Expire();Right.Expire();
        Get<Button>("Reconnect").Visibility=Visibility.Visible;
        Help("已停止 · 设备、通道或授权发生变化。请重新选择原设备并确认，旧任务不会自动继续。",true);
    }
    async void TestSpeed(){
        if(Running||!Active||Mounted||!Confirm("对 "+Bound.Info.Name+" 做一次双向测速？\n\n将在电脑临时目录和 Android 的 Download 下新建独立测速目录，传输 256 MiB 随机文件并回读，校验后清理。可在传输中心取消。"))return;
        string result;
        try{result=await Measure(Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar));}
        catch(Exception ex){Help(ex.GetBaseException().Message,true);return;}
        if(!closed&&!closing)MessageBox.Show(Window,result,"双向测速 · "+Bound.Badge,MessageBoxButton.OK,MessageBoxImage.Information);
    }
    internal async Task<string> Measure(string home){
        if(!Active||Running||Mounted)throw new IOException("请先结束当前传输或卸载盘符");
        var endpoint=remote;
        probe=new CancellationTokenSource();
        var token=probe.Token;
        Help("正在准备 256 MiB 随机文件，完成后将核对摘要并清理测试目录");
        Update();
        try{
            measurement=Task.Run(()=>SpeedProbe.Run(endpoint,home,job=>Window.Dispatcher.Invoke(()=>{
                if(!Active||closed||!Bound.Same(selected()))throw new Disconnected();
                var row=new TransferRow(job);
                rows.Add(row);Jobs.SelectedItem=row;Jobs.ScrollIntoView(row);
                Help("正在双向测速   ·   请等待上传、回读和校验完成");
            }),token));
            var result=await measurement;
            if(Active&&!closing)Help(result.Split('\n')[0]+(result.Contains("清理未确认")?" · 清理未确认":""),!result.Contains("双向一致")||result.Contains("清理未确认"));
            return result;
        }finally{measurement=null;probe.Dispose();probe=null;if(!closed)Update();}
    }
    void Mount(){MountPath(null);}
    internal async void MountPath(string path){
        if(mounting||!Active)return;
        if(drive!=null){
            if(path!=null){Help("已有磁盘，请使用上方的打开按钮");return;}
            if(drive.Busy){Help("文件仍在写回，请等待校验完成再卸载",true);return;}
            Detach();Help("磁盘已卸载，双栏仍可用");return;
        }
        if(path==null&&!Right.Ready){Help("请先打开设备目录",true);return;}
        path=path??Right.Current;
        if(!Confirm("将 "+Bound.Info.Name+" 的 "+path+" 映射为本机磁盘？\n\nWindows 应用可读写该目录，按需读取会占用本机空间。关闭文件后自动写回，旧版本移入原目录回收站。请等待校验完成后再卸载。\n\n断线后盘符移除，未确认的数据保留在本机缓存。"))return;
        if(!Active)return;
        if(!Bound.Same(selected())||Bound.Epoch?.Alive!=true){Help("设备或传输通道已改变，请重新选择",true);return;}
        var d=new NativeDrive(remote,path);
        drive=d;mounting=true;
        try{
            await Task.Run(()=>d.Start());
            if(drive!=d||!Active)return;
            Get<Button>("DriveOpen").Content="打开 "+d.Letter;
            Get<Button>("DriveOpen").Visibility=Visibility.Visible;
            Get<TextBlock>("DriveAction").Text="卸载磁盘";
            Get<Button>("Mount").ToolTip="仅映射 "+path+"。关闭后卸载，本机缓存 "+d.Cache;
            System.Diagnostics.Process.Start("explorer.exe",d.Letter+"\\");
        }catch(Exception ex){
            if(drive==d){Detach();Help("挂载失败 · "+ex.GetBaseException().Message,true);}
        }finally{mounting=false;}
    }
    void Detach(){
        var d=drive;if(d==null)return;
        drive=null;
        d.Dispose();
        retained=d.Cache;
        Get<Button>("Cache").Visibility=Directory.Exists(retained)?Visibility.Visible:Visibility.Collapsed;
        Get<Button>("Cache").ToolTip=retained;
        Get<Button>("DriveOpen").Visibility=Visibility.Collapsed;
        Get<TextBlock>("DriveAction").Text="挂载为磁盘";
        Get<Button>("Mount").ToolTip="将右侧当前目录映射为 Windows 盘符";
        if(d.NeedsReview&&!closed)MessageBox.Show(Window,"有写回未确认，请从本机缓存取回文件。\n"+retained,ProductInfo.Name);
    }
    void Reconnect(){
        var p=selected();
        if(Running||p==null||p.Info.Anonymous||p.Key!=Bound.Key||p.Info.Model!=Bound.Info.Model||p.Epoch?.Alive!=true)
            throw new IOException("请等待任务停止并选中原设备。无可信序列号时请关闭此窗口，重新打开文件管理");
        if(!Confirm("确认重新绑定 "+p.Info.Name+"  "+p.Badge+"？\n历史任务保持停止，可手动重试复制。"))return;
        if(!p.Same(selected()))throw new Disconnected();
        Start(p,Left.Current,Right.Current);
    }
    public void Help(string message,bool error=false){
        var t=Get<TextBlock>("Help");t.Text=message;t.ToolTip=message;
        t.Foreground=(Brush)new BrushConverter().ConvertFromString(error?"#FFB69E":"#BFD0E8");
    }
    public bool Confirm(string question)=>MessageBox.Show(Window,question,ProductInfo.Name+" · "+Bound.Badge,MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
    void Button(string id,Action action){Get<Button>(id).Click+=(s,e)=>{try{action();}catch(Exception ex){Help(ex.Message,true);}};}
    TransferRow Chosen=>Jobs.SelectedItem as TransferRow;
    void DrawMeter(TransferRow row){
        var rate=Get<TextBlock>("MeterRate");
        var hint=Get<TextBlock>("MeterHint");
        var label=Get<TextBlock>("MeterTitle");
        var trace=Get<System.Windows.Shapes.Polyline>("Trace");
        var fill=Get<System.Windows.Shapes.Polygon>("TraceArea");
        var points=row?.History;
        bool show=points!=null&&points.Length>1&&points.Max()>0;
        trace.Visibility=fill.Visibility=show?Visibility.Visible:Visibility.Collapsed;
        label.Text=row==null?"传输监测":row.Phase+(row.Job.Lanes>1?"   ·   "+row.Job.Lanes+" 路":"");
        rate.Text=row==null?"等待任务":row.ShowElapsed?Math.Max(1,row.Job.Clock.ElapsedMilliseconds).ToString("N0")+" ms":row.Rate;
        hint.Text=row==null?"双栏拖放即可复制":row.Context;
        Get<Viewbox>("Graph").Visibility=show?Visibility.Visible:Visibility.Collapsed;
        Get<StackPanel>("RateBadge").Visibility=show?Visibility.Collapsed:Visibility.Visible;
        Get<TextBlock>("RateBadgeText").Text=row==null?"选择文件开始":row.Job.State==Stage.Done?FileNames.Units(Interlocked.Read(ref row.Job.Count)):row.State;
        rate.ToolTip=row!=null&&row.RateValue>=0?(row.RateValue*8/1000000).ToString("0.##")+" Mbps · 仅计传输阶段":null;
        Get<TextBlock>("BitRate").Text=row!=null&&row.RateValue>=125000?(row.RateValue*8/1000000).ToString("0.#")+" Mbps":"";
        if(!show)return;
        var line=new PointCollection();
        double peak=points.Max();
        for(int i=0;i<points.Length;i++)line.Add(new Point(164.0*i/(points.Length-1),31-28*points[i]/peak));
        trace.Points=line;
        var area=line.Clone();
        area.Add(new Point(164,33));area.Add(new Point(0,33));
        fill.Points=area;
    }
    void Update(){
        if(!detached)Observe(selected());
        Get<Button>("TestSpeed").IsEnabled=Active&&!Running&&!Mounted;
        Get<Button>("TestSpeed").Visibility=Mounted?Visibility.Collapsed:Visibility.Visible;
        Get<Button>("Mount").IsEnabled=probe==null&&Active&&!mounting&&(Right.Ready||drive!=null);
        if(drive!=null){
            var j=drive.Writing;
            var message=drive.Letter+"  "+drive.Root+"   ·   "+drive.Last;
            if(j!=null)message+="  "+(j.DataClock.Elapsed.TotalSeconds>0.2?FileNames.Units((long)(Interlocked.Read(ref j.Count)/j.DataClock.Elapsed.TotalSeconds))+"/s   ":"")+j.Status+"  "+j.Lanes+" 路  "+FileNames.Units(Interlocked.Read(ref j.Count))+" / "+FileNames.Units(Interlocked.Read(ref j.Total));
            if(message!=driveMessage){
                driveMessage=message;Help(message,drive.NeedsReview);
                if(!drive.Busy&&Right.Ready&&drive.Last.StartsWith("写回校验通过"))Right.RefreshSoon();
            }
        }
        foreach(var r in rows)r.Update();
        var item=Chosen;
        Get<StackPanel>("Idle").Visibility=rows.Count==0?Visibility.Visible:Visibility.Collapsed;
        DrawMeter(item??rows.LastOrDefault());
        Get<Button>("Retry").IsEnabled=Active&&item?.Job.CanRetry==true;
        Get<Button>("Cancel").IsEnabled=item!=null&&!item.Job.Finished;
        Get<Button>("Stop").IsEnabled=probe!=null||!queue.Completion.IsCompleted||drive!=null;
        Get<TextBlock>("Stats").Text=rows.Count==0?"暂无任务":rows.Count(x=>x.Job.State==Stage.Done)+" / "+rows.Count+" 已完成"+(rows.Any(x=>x.Job.CanRetry)?"   ·   "+rows.Count(x=>x.Job.CanRetry)+" 可重试":"");
        var detail=Get<TextBlock>("Detail");
        detail.Text=rows.Count==0?"选择文件后点击发送或保存，也可以在两栏之间拖放。":item?.Summary??"选择任务可查看详情";
        detail.ToolTip=item?.Description??detail.Text;
    }
    void Retry(){
        var j=Chosen?.Job;
        if(j==null||!j.CanRetry)return;
        var old=(j.From as AdbFileEndpoint)??(j.To as AdbFileEndpoint);
        if(old!=null&&old!=remote&&(old.Port.Key!=Bound.Key||Bound.Info.Anonymous||!Confirm("确认在 "+Bound.Badge+" 从头复制？同名文件将保留两份。")))return;
        if(j.Policy==Conflict.ReplaceFile&&!Confirm("重试时仍允许替换同名的本机文件？"))return;
        Enqueue(j.Again(old,old==null?null:remote));
    }
    public async void Enqueue(TransferJob job){
        if(probe!=null){Help("请等待双向测速完成，或先点击全部取消",true);return;}
        Observe(selected());
        if(!Active)return;
        var row=new TransferRow(job);
        rows.Add(row);Jobs.SelectedItem=row;Jobs.ScrollIntoView(row);
        var batch=queue;
        await batch.Enqueue(job);
        if(closed||batch!=queue)return;
        Update();
        if(job.State==Stage.Offline)Observe(null);
        if(!Active)return;
        if(job.CanRetry)Help(job.Status+" · "+job.Detail,true);
        if(job.State==Stage.Done){
            if(job.To==local||job.From==local&&job.Operation!=Work.Copy)Left.RefreshSoon();
            if(job.To==remote||job.From==remote&&job.Operation!=Work.Copy)Right.RefreshSoon();
        }
    }
    public void Copy(FilePane source,IEnumerable<Entry> items,FilePane target,string destination=null){
        if(!Active||!target.Ready)throw new IOException("请先打开可用的目标目录");
        var dest=destination??target.Current;
        var list=items.ToArray();
        if(list.Length==0)throw new IOException("请先选择文件或文件夹");
        var policy=(Conflict)Get<ComboBox>("Policy").SelectedIndex;
        if(policy==Conflict.ReplaceFile){
            if(target==Right){policy=Conflict.KeepBoth;Help("Android 不执行原位替换。同名时将保留两份。");}
            else if(!Confirm("允许替换 "+dest+" 中与这 "+list.Length+" 项同名的本机文件？文件夹仍保留两份。"))return;
        }
        foreach(var item in list)Enqueue(new TransferJob(source.Endpoint,item.Path,target.Endpoint,dest,item.Version==null?null:item,policy));
    }
    public void SendFiles(){
        var dialog=new OpenFileDialog{Multiselect=true,Title="发送到 "+Bound.Info.Name+" · "+Right.Current};
        if(dialog.ShowDialog(Window)==true)Copy(Left,dialog.FileNames.Select(p=>new Entry{Path=p}),Right);
    }
}
}
