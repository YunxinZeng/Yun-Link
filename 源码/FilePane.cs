using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DroidDesk {
internal sealed class FileRow : INotifyPropertyChanged {
    internal readonly Entry Item;
    public FileRow(Entry e){Item=e;}
    public string Name=>Item.Name;
    public long Size=>Item.Size;
    public string Amount=>Item.Amount;
    public DateTime Changed=>Item.Changed;
    public string When=>Item.When;
    public string PathText=>Item.Path;
    bool Media=>Regex.IsMatch(Name,@"\.(mp4|mkv|webm|avi|mov|mp3|ogg|flac|wav|m4a)$",RegexOptions.IgnoreCase);
    bool TextFile=>Regex.IsMatch(Name,@"\.(txt|log|csv|json|xml|md|yml|ini)$",RegexOptions.IgnoreCase);
    public string Tint=>Item.Folder||image!=null?"Transparent":Media?"#F1EAFF":TextFile?"#DEF6F2":"#EDF3FF";
    public string Ink=>Media?"#8556CC":TextFile?"#138473":"#5279C0";
    public Visibility FolderVisible=>Item.Folder?Visibility.Visible:Visibility.Collapsed;
    public string Icon=>image!=null||Item.Folder?"":Item.Blocked?"\uE72E":Media?"\uE768":TextFile?"\uE8FD":IsImage?"\uEB9F":"\uE7C3";
    public bool IsImage=>Regex.IsMatch(Name,@"\.(png|jpg|jpeg|bmp|gif|tiff?)$",RegexOptions.IgnoreCase);
    BitmapSource image;
    bool requested;
    public BitmapSource Thumbnail {get{
        if(!requested&&IsImage&&!Item.Blocked&&!Item.Folder&&Size<=8*1024*1024){
            requested=true;Request?.Invoke(this);
        }
        return image;
    }}
    internal Action<FileRow> Request;
    public void Display(BitmapSource source){image=source;PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(""));}
    public event PropertyChangedEventHandler PropertyChanged;
}

internal sealed class FilePane {
    readonly FileManagerWindow view;
    readonly bool android;
    public readonly FileEndpoint Endpoint;
    public readonly Border Root=FileManagerWindow.Load<Border>("FilePane.xaml");
    readonly DataGrid rows;
    readonly ContextMenu menu=new ContextMenu();
    readonly Stack<string> previous=new Stack<string>(),next=new Stack<string>();
    readonly DispatcherTimer refresh=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(300)};
    readonly DispatcherTimer search=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(150)};
    readonly SemaphoreSlim thumbnails=new SemaphoreSlim(2);
    readonly CancellationTokenSource life=new CancellationTokenSource();
    CancellationTokenSource page=new CancellationTokenSource();
    List<FileRow> items=new List<FileRow>();
    Entry[] clipboard;
    bool moving;
    Entry[] bins=new Entry[0];
    public string Current {get;private set;}
    public bool Ready {get;private set;}
    internal T Get<T>(string name)=>(T)Root.FindName(name);
    Button Button(string id)=>Get<Button>(id);
    TextBox Search=>Get<TextBox>("Search");
    FilePane Other=>android?view.Left:view.Right;
    Entry[] Selection=>rows.SelectedItems.Cast<FileRow>().Select(x=>x.Item).ToArray();
    void Safe(Action act){try{if(view.Active&&!life.IsCancellationRequested)act();}catch(Exception ex){view.Help(ex.Message,true);}}
    void On(string id,Action act)=>Button(id).Click+=(s,e)=>Safe(act);
    void Add(string title,Action act,string key=""){
        var m=new MenuItem{Header=title,InputGestureText=key,Padding=new Thickness(8,5,8,5)};
        m.Click+=(s,e)=>Safe(act);menu.Items.Add(m);
    }
    public FilePane(FileManagerWindow owner,FileEndpoint ep,bool isAndroid){
        view=owner;Endpoint=ep;android=isAndroid;rows=Get<DataGrid>("Rows");
        Get<TextBlock>("Title").Text=android?(view.Bound.Info.Tablet?"平板":"手机")+" · 共享存储":"此电脑";
        if(android){
            Get<TextBlock>("Symbol").Foreground=new SolidColorBrush(Color.FromRgb(0,130,111));
            Get<Border>("SymbolPlate").Background=new SolidColorBrush(Color.FromRgb(220,247,241));
        }
        Get<TextBlock>("Symbol").Text=android?view.Bound.Info.Glyph:"\uE7F4";
        Button("Send").Content=android?"←  保存到电脑":"发送到设备  →";
        On("Back",()=>History(previous,next));On("Forward",()=>History(next,previous));
        On("Up",()=>Go(ep.Parent(Current)));On("Refresh",()=>Go(Current));
        On("Send",()=>view.Copy(this,Selection,Other));
        On("Choose",Choose);
        On("EditPath",()=>Edit(true));
        Get<TextBox>("Path").LostKeyboardFocus+=(s,e)=>Edit(false);
        Get<ScrollViewer>("Trail").PreviewMouseWheel+=(s,e)=>{
            var trail=(ScrollViewer)s;trail.ScrollToHorizontalOffset(trail.HorizontalOffset-e.Delta);e.Handled=true;
        };
        Button("Choose").Content=android?"根目录":"选择目录";
        On("Create",Create);On("Paste",Paste);On("Bin",RecycleBin);
        Button("Paste").IsEnabled=false;
        On("More",()=>{menu.PlacementTarget=Button("More");menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;menu.IsOpen=true;});
        Add("打开或预览",Open,"Enter");
        Add(android?"保存到电脑":"发送到设备",()=>view.Copy(this,Selection,Other));
        Add("复制到同侧",()=>Remember(false),"Ctrl+C");Add("移动到同侧",()=>Remember(true),"Ctrl+X");Add("在此粘贴",Paste,"Ctrl+V");
        menu.Items.Add(new Separator());
        Add("复制名称",()=>CopyText(false));Add("复制完整路径",()=>CopyText(true));
        Add("重命名",Rename,"F2");Add("移入回收站",Recycle,"Del");
        rows.ContextMenu=menu;
        rows.ContextMenuOpening+=(s,e)=>{menu.PlacementTarget=rows;menu.Placement=System.Windows.Controls.Primitives.PlacementMode.MousePoint;};
        rows.MouseDoubleClick+=(s,e)=>{if(RowAt(e.OriginalSource)!=null)Safe(Open);};
        rows.SelectionChanged+=(s,e)=>Summary();
        Root.PreviewKeyDown+=Keys;
        Get<TextBox>("Path").KeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;Safe(()=>Go(Get<TextBox>("Path").Text));}};
        refresh.Tick+=(s,e)=>{refresh.Stop();if(Ready)Go(Current);};
        search.Tick+=(s,e)=>{search.Stop();Filter();};
        Search.TextChanged+=(s,e)=>{search.Stop();search.Start();};
        InitDrag();
        Places();
    }
    public void Expire(){
        refresh.Stop();search.Stop();life.Cancel();page.Cancel();
        Ready=false;Root.IsEnabled=false;items.Clear();rows.ItemsSource=null;
        Get<TextBlock>("Empty").Text="连接已停止";
        Get<TextBlock>("Summary").Text="请核对设备后重新打开";
    }
    void Edit(bool active){
        var box=Get<TextBox>("Path");
        Get<Border>("AddressBar").Visibility=active?Visibility.Collapsed:Visibility.Visible;
        box.Visibility=active?Visibility.Visible:Visibility.Collapsed;
        if(active){box.Focus();box.SelectAll();}
    }
    void Choose(){
        if(android){Go(Endpoint.Root(Current));return;}
        using(var dialog=new System.Windows.Forms.FolderBrowserDialog{Description="选择本机目录",SelectedPath=Current,ShowNewFolderButton=false}){
            if(dialog.ShowDialog()==System.Windows.Forms.DialogResult.OK)Go(dialog.SelectedPath);
        }
    }
    void Link(Panel panel,string name,string path,bool crumb=false){
        var button=new Button{Content=new TextBlock{Text=name,TextTrimming=TextTrimming.CharacterEllipsis},ToolTip=path,
            Style=(Style)Root.Resources["Item"],MaxWidth=crumb?137:165,FontSize=12,Height=26,Padding=new Thickness(6,0,6,0)};
        if(crumb){button.Foreground=Brushes.RoyalBlue;button.FontWeight=FontWeights.SemiBold;}
        button.Click+=(s,e)=>Safe(()=>Go(path));panel.Children.Add(button);
    }
    async void Places(){
        var box=Get<StackPanel>("Places");
        if(!android){
            var home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            Link(box,"桌面",Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            if(Directory.Exists(Path.Combine(home,"Downloads")))Link(box,"下载",Path.Combine(home,"Downloads"));
            Link(box,"文档",Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            Link(box,"图片",Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
            foreach(var drive in DriveInfo.GetDrives().Where(x=>x.DriveType==DriveType.Fixed).Take(4))Link(box,drive.Name,drive.Name);
            return;
        }
        var names=new[]{"Download","DCIM","Pictures","Movies","Documents"};
        foreach(var name in names){
            try{
                var path=Endpoint.Join(AdbFileEndpoint.Storage,name);
                var item=await Task.Run(()=>Endpoint.Get(path,life.Token));
                if(life.IsCancellationRequested)return;
                if(item?.Folder==true&&!item.Blocked)Link(box,name,path);
            }catch{if(life.IsCancellationRequested)return;}
        }
    }
    void Trail(){
        var box=Get<StackPanel>("Crumbs");box.Children.Clear();
        var top=Endpoint.Root(Current);
        var segments=Current.Substring(top.Length).Split(new[]{Endpoint.Separator},StringSplitOptions.RemoveEmptyEntries);
        Link(box,android?"共享存储":top,top,true);
        var path=top;
        int index=0;
        foreach(var name in segments){
            path=Endpoint.Join(path,name);
            box.Children.Add(new TextBlock{Text=" › ",Foreground=Brushes.SlateGray});
            index++;
            if(index<=segments.Length-2){
                box.Children.RemoveAt(box.Children.Count-1);
                if(index==segments.Length-2){
                    var more=new Button{Content="…",Style=(Style)Root.Resources["Item"],ToolTip="上级目录"};
                    var parents=new ContextMenu{PlacementTarget=more,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
                    var current=top;
                    foreach(var part in segments.Take(index)){
                        current=Endpoint.Join(current,part);
                        var folder=current;
                        var menuItem=new MenuItem{Header=new TextBlock{Text=part},ToolTip=folder};
                        menuItem.Click+=(s,e)=>Safe(()=>Go(folder));parents.Items.Add(menuItem);
                    }
                    more.Click+=(s,e)=>parents.IsOpen=true;
                    box.Children.Add(more);
                }
                continue;
            }
            Link(box,name,path,true);
        }
        Root.Dispatcher.BeginInvoke(new Action(()=>Get<ScrollViewer>("Trail").ScrollToRightEnd()),DispatcherPriority.Loaded);
    }
    void History(Stack<string> pop,Stack<string> push){
        if(pop.Count==0)return;
        push.Push(Current);Go(pop.Pop(),false);
    }
    public void RefreshSoon(){refresh.Stop();refresh.Start();}
    internal async void Go(string path,bool remember=true){
        if(life.IsCancellationRequested)return;
        try{
            if(!android)path=LocalFileEndpoint.Normalize(path);
            else{
                path=path.TrimEnd('/');
                if(path!=AdbFileEndpoint.Storage&&!path.StartsWith(AdbFileEndpoint.Storage+"/",StringComparison.Ordinal))throw new IOException("请输入 /sdcard 下的目录");
                foreach(var part in path.Split('/').Skip(2)){FileNames.Validate(part,false);if(FileNames.Reserved(part))throw new IOException("请通过回收站恢复");}
            }
            if(path.Split(Endpoint.Separator).Any(FileNames.Reserved))throw new IOException("内部任务目录不可浏览");
        }catch(Exception ex){view.Help(ex.Message,true);return;}
        page.Cancel();page=new CancellationTokenSource();
        var ct=page.Token;
        bool changed=Current!=path;
        if(changed&&remember&&Current!=null){previous.Push(Current);next.Clear();}
        if(changed)Search.Clear();
        Current=path;
        Ready=false;
        Edit(false);Get<TextBox>("Path").Text=path;
        Get<Border>("AddressBar").ToolTip=path;
        Trail();
        Button("Back").IsEnabled=previous.Count>0;Button("Forward").IsEnabled=next.Count>0;
        Button("Up").IsEnabled=path!=Endpoint.Root(path);
        items.Clear();rows.ItemsSource=null;bins=new Entry[0];
        Get<TextBlock>("Empty").Text="正在读取…";
        Button("Create").IsEnabled=Button("Bin").IsEnabled=Button("Send").IsEnabled=false;
        Summary();
        try{
            var result=await Task.Run(()=>{
                var entries=Endpoint.List(path,ct);
                var list=entries.Where(x=>!FileNames.Reserved(x.Name)&&!x.Blocked)
                    .OrderByDescending(x=>x.Folder).ThenBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase)
                    .Select(x=>new FileRow(x){Request=Thumbnail}).ToList();
                var deleted=entries.Where(x=>x.Folder&&x.Name.StartsWith(".AndroidDesk-trash-")&&FileNames.Reserved(x.Name)).ToArray();
                return Tuple.Create(list,deleted);
            },ct);
            if(ct.IsCancellationRequested||!view.Active)return;
            items=result.Item1;bins=result.Item2;Ready=true;
            if(changed&&SystemParameters.ClientAreaAnimation)
                rows.BeginAnimation(UIElement.OpacityProperty,new System.Windows.Media.Animation.DoubleAnimation(.45,1,TimeSpan.FromMilliseconds(150)));
            Button("Create").IsEnabled=Button("Send").IsEnabled=true;
            Button("Bin").IsEnabled=bins.Length>0;
            Button("Bin").Content=bins.Length>0?"回收站 "+bins.Length:"回收站";
            Filter();
        }catch(Exception e){
            if(ct.IsCancellationRequested)return;
            var ex=e.GetBaseException();
            Get<TextBlock>("Empty").Text=(ex is UnauthorizedAccessException?"权限不足":ex is Disconnected?"设备离线":"读取失败")+" · "+ex.Message;
            if(ex is Disconnected)view.Observe(null);
        }
    }
    void Filter(){
        if(!Ready)return;
        var word=Search.Text.Trim();
        var list=word.Length==0?items:items.Where(x=>x.Name.IndexOf(word,StringComparison.CurrentCultureIgnoreCase)>=0).ToList();
        rows.ItemsSource=list;
        foreach(var column in rows.Columns)column.SortDirection=null;
        Get<TextBlock>("Empty").Text=list.Count>0?"":word.Length>0?"没有匹配的项目":"此目录为空";
        Summary();
    }
    void Summary(){
        Button("Send").IsEnabled=Ready&&rows.SelectedItems.Count>0;
        Get<TextBlock>("Summary").Text=Ready?rows.Items.Count+" 项    ·    已选 "+rows.SelectedItems.Count+"    ·    双击打开或预览":"";
    }
    void Keys(object sender,KeyEventArgs e){
        var alt=Keyboard.Modifiers==ModifierKeys.Alt;
        var k=alt?e.SystemKey:e.Key;
        var ctrl=Keyboard.Modifiers==ModifierKeys.Control;
        Action act=null;
        if(ctrl&&k==Key.L)act=()=>Edit(true);
        else if(k==Key.Escape)act=()=>Edit(false);
        else if(ctrl&&k==Key.F)act=()=>{Search.Focus();Search.SelectAll();};
        else if(k==Key.F5)act=()=>Go(Current);
        else if(Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Shift)&&k==Key.N&&Ready)act=Create;
        else if(alt&&k==Key.Left)act=()=>History(previous,next);
        else if(alt&&k==Key.Right)act=()=>History(next,previous);
        else if(alt&&k==Key.Up)act=()=>Go(Endpoint.Parent(Current));
        else if(rows.IsKeyboardFocusWithin){
            if(ctrl&&(k==Key.C||k==Key.X))act=()=>Remember(k==Key.X);
            else if(ctrl&&k==Key.V)act=Paste;
            else if(k==Key.F2)act=Rename;
            else if(k==Key.Delete)act=Recycle;
            else if(k==Key.Enter||k==Key.Space)act=Open;
            else if(k==Key.Back)act=()=>Go(Endpoint.Parent(Current));
        }
        if(act!=null){e.Handled=true;Safe(act);}
    }
    DataGridRow RowAt(object source)=>source is DependencyObject d?ItemsControl.ContainerFromElement(rows,d) as DataGridRow:null;
    static FilePane dragging;
    static Entry[] dragged;
    void InitDrag(){
        Point? start=null;
        rows.PreviewMouseLeftButtonDown+=(s,e)=>{
            var row=RowAt(e.OriginalSource);start=row!=null?(Point?)e.GetPosition(rows):null;
            if(row!=null&&row.IsSelected&&rows.SelectedItems.Count>1&&Keyboard.Modifiers==ModifierKeys.None)e.Handled=true;
        };
        rows.PreviewMouseMove+=(s,e)=>{
            if(!start.HasValue||e.LeftButton!=MouseButtonState.Pressed||(e.GetPosition(rows)-start.Value).Length<6||dragging!=null)return;
            start=null;if(Selection.Length==0)return;
            try{
                dragging=this;dragged=Selection;
                var data=new DataObject("AndroidDesk.InternalCopy","copy");
                DragDrop.DoDragDrop(rows,data,DragDropEffects.Copy);
            }catch(Exception ex){view.Help(ex.Message,true);}finally{dragging=null;dragged=null;}
        };
        Root.PreviewDragOver+=(s,e)=>{
            bool allowed=Ready&&(dragging==null?e.Data.GetDataPresent(DataFormats.FileDrop):dragging.view==view);
            e.Effects=allowed?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;
            if(allowed)Root.BorderBrush=Brushes.RoyalBlue;
        };
        Root.DragLeave+=(s,e)=>Root.ClearValue(Border.BorderBrushProperty);
        Root.PreviewDrop+=(s,e)=>{
            Root.ClearValue(Border.BorderBrushProperty);e.Handled=true;e.Effects=DragDropEffects.None;
            Safe(()=>{
                var hit=RowAt(e.OriginalSource)?.Item as FileRow;
                var dest=hit?.Item.Folder==true?hit.Item.Path:Current;
                if(dragging!=null&&dragging.view==view){
                    if(dragging==this&&dest==Current)return;
                    view.Copy(dragging,dragged,this,dest);
                }else if(dragging==null&&e.Data.GetData(DataFormats.FileDrop) is string[] paths)
                    view.Copy(view.Left,paths.Select(p=>new Entry{Path=LocalFileEndpoint.Normalize(p)}),this,dest);
                else return;
                e.Effects=DragDropEffects.Copy;
            });
        };
    }
    Entry One(){
        var selected=Selection;
        if(selected.Length!=1)throw new IOException("请只选择一个项目");
        return selected[0];
    }
    void CopyText(bool path){
        var selected=Selection;
        if(selected.Length>0)Clipboard.SetText(string.Join(Environment.NewLine,selected.Select(x=>path?x.Path:x.Name)));
    }
    void Remember(bool move){
        if(Selection.Length==0)return;
        clipboard=Selection;moving=move;Button("Paste").IsEnabled=true;
        view.Help("已选择 "+clipboard.Length+" 项，请在同一栏打开目标目录并粘贴"+(move?"移动":"复制"));
    }
    void Paste(){
        if(clipboard==null||!Ready)return;
        if(!moving)view.Copy(this,clipboard,this);
        else{
            if(!view.Confirm("将 "+clipboard.Length+" 项移动到 "+Current+"？"))return;
            foreach(var x in clipboard)view.Enqueue(new TransferJob(Endpoint,x.Path,Endpoint,Current,x,Conflict.KeepBoth,Work.Move));
            clipboard=null;Button("Paste").IsEnabled=false;
        }
    }
    string Ask(string title,string value){
        var edit=new TextBox{Text=value,Margin=new Thickness(0,0,0,12)};
        var yes=new Button{Content="确定",IsDefault=true,Style=(Style)view.Window.FindResource("Primary"),HorizontalAlignment=HorizontalAlignment.Right};
        var panel=new StackPanel{Margin=new Thickness(18)};
        panel.Children.Add(edit);panel.Children.Add(yes);
        var dialog=new Window{Owner=view.Window,WindowStartupLocation=WindowStartupLocation.CenterOwner,Title=title,Content=panel,
            SizeToContent=SizeToContent.Height,Width=420,ResizeMode=ResizeMode.NoResize};
        yes.Click+=(s,e)=>dialog.DialogResult=true;
        dialog.Loaded+=(s,e)=>{edit.Focus();edit.SelectAll();};
        dialog.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape)dialog.Close();};
        if(dialog.ShowDialog()!=true||!view.Active)return null;
        FileNames.Validate(edit.Text,!android);
        if(FileNames.Reserved(edit.Text))throw new IOException("名称已保留");
        return edit.Text;
    }
    async void Create(){
        try{
            var name=Ask("新建文件夹","新建文件夹");
            if(name==null||!Ready)return;
            var path=Endpoint.Join(Current,name);
            await Task.Run(()=>Endpoint.Make(path,life.Token));RefreshSoon();
        }catch(Exception ex){if(view.Active)view.Help(ex.GetBaseException().Message,true);}
    }
    void Rename(){
        var entry=One();var name=Ask("重命名",entry.Name);
        if(name==null||name==entry.Name)return;
        view.Enqueue(new TransferJob(Endpoint,entry.Path,Endpoint,Endpoint.Parent(entry.Path),entry,Conflict.KeepBoth,Work.Move,name));
    }
    void Recycle(){
        var selected=Selection;
        if(selected.Length==0||!view.Confirm("将以下 "+selected.Length+" 项移入当前目录的回收站？\n"+string.Join("\n",selected.Take(5).Select(x=>x.Name))+"\n可从原目录恢复，仍占用存储空间。"))return;
        foreach(var x in selected)view.Enqueue(new TransferJob(Endpoint,x.Path,Endpoint,Current,x,Conflict.KeepBoth,Work.Recycle));
    }
    async void RecycleBin(){
        var ct=page.Token;
        var popup=new ContextMenu{PlacementTarget=Button("Bin")};
        foreach(var bin in bins){
            try{
                var original=await Task.Run(()=>Transfers.Original(Endpoint,bin,ct,out var unused));
                if(ct.IsCancellationRequested)return;
                var item=new MenuItem{Header="恢复 "+Endpoint.Leaf(original)+"  ·  "+bin.When,ToolTip=original};
                item.Click+=(s,e)=>{if(!ct.IsCancellationRequested&&view.Confirm("恢复到 "+original+"？"))view.Enqueue(new TransferJob(Endpoint,bin.Path,Endpoint,Current,bin,Conflict.KeepBoth,Work.Restore));};
                popup.Items.Add(item);
            }catch(Exception ex){if(ct.IsCancellationRequested)return;popup.Items.Add(new MenuItem{Header=ex.GetBaseException().Message,IsEnabled=false});}
        }
        popup.IsOpen=true;
    }
    static BitmapSource ImageData(byte[] bytes,int width){
        using(var stream=new MemoryStream(bytes)){
            var img=new BitmapImage();
            img.BeginInit();img.CacheOption=BitmapCacheOption.OnLoad;img.DecodePixelWidth=width;img.StreamSource=stream;img.EndInit();img.Freeze();
            return img;
        }
    }
    async void Thumbnail(FileRow file){
        var ct=page.Token;
        try{
            await thumbnails.WaitAsync(ct);
            try{
                var image=await Task.Run(()=>ImageData(Endpoint.Bytes(file.Item.Path,8*1024*1024,ct),60),ct);
                if(!ct.IsCancellationRequested)file.Display(image);
            }finally{thumbnails.Release();}
        }catch{ /* Keep a file-type icon for unavailable or unsupported thumbnails. */ }
    }
    async void Open(){
        var ct=page.Token;
        try{
            var x=One();
            if(x.Folder){Go(x.Path);return;}
            bool image=new FileRow(x).IsImage;
            bool text=Regex.IsMatch(x.Name,@"\.(txt|log|md|csv|json|xml|ini|yaml|yml|html|cs|java|kt|css|js|py)$",RegexOptions.IgnoreCase);
            if(!image&&!text)throw new IOException("仅内置图片和文本预览，其他文件请先保存到电脑");
            int limit=image?32*1024*1024:2*1024*1024;
            if(x.Size>limit)throw new IOException("超过预览上限 "+FileNames.Units(limit)+"，请先保存");
            var data=await Task.Run(()=>Endpoint.Bytes(x.Path,limit,ct),ct);
            object content;
            if(image){
                var source=await Task.Run(()=>ImageData(data,1400),ct);
                content=new Image{Source=source,Stretch=Stretch.Uniform};
            }else{
                using(var reader=new StreamReader(new MemoryStream(data),AdbWire.Utf8,true))
                    content=new TextBox{IsReadOnly=true,Text=reader.ReadToEnd(),TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(16)};
            }
            if(ct.IsCancellationRequested)return;
            var win=new Window{Owner=view.Window,Title=x.Name+" · 只读预览",Content=content,Width=Math.Min(780,view.Window.ActualWidth),Height=Math.Min(610,view.Window.ActualHeight),WindowStartupLocation=WindowStartupLocation.CenterOwner};
            win.KeyDown+=(s,e)=>{if(e.Key==Key.Escape)win.Close();};
            win.Show();
        }catch(Exception ex){if(!ct.IsCancellationRequested)view.Help(ex.GetBaseException().Message,true);}
    }
}
}
