// iPhone and iPad file sharing. Reuse Mirract's document service, which accepts
// explicitly file-sharing-enabled apps. Never interpret an iOS path as a local path.
using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace DroidDesk {
internal partial class Desk {
    sealed class AppleEntry {
        public string Name,Path,Modified;
        public bool Folder;
        public long Size;
        public override string ToString()=>Folder?"文件夹   ·   "+Name:Name+"    ·    "+FileNames.Units(Size);
    }
    static AppleEntry ParseEntry(Dictionary<string,object> row,string folder){
        var name=Field(row,"name");var path=Field(row,"path");string type=Field(row,"type");
        if(type!="file"&&type!="directory"||String.IsNullOrEmpty(name)||name=="."||name==".."||
           name.Contains("/")||name.Contains("\\")||path!=(folder==""?name:folder+"/"+name)||
           !long.TryParse(Field(row,"size"),out var length)||length<0)return null;
        return new AppleEntry{Name=name,Path=path,Folder=type=="directory",Size=length,Modified=Field(row,"modified")};
    }
    // Assemble the chosen file beside its final destination and commit only a
    // contiguous, complete read of one version. File.Move cannot overwrite a race.
    static async Task SaveAppleFile(AppleEntry file,string target,Func<long,Task<Dictionary<string,object>>> next,
                                    Func<bool> active,Action<long> progress){
        var tmp=Path.Combine(Path.GetDirectoryName(target),".LinkDesk-"+Guid.NewGuid().ToString("N")+".part");
        bool made=false;
        try{
            using(var sink=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true)){
                made=true;long pos=0;
                for(;;){
                    if(!active())throw new OperationCanceledException();
                    var slice=await next(pos);
                    if(!active())throw new OperationCanceledException();
                    if(!long.TryParse(Field(slice,"offset"),out var start)||start!=pos||
                       !long.TryParse(Field(slice,"size"),out var length)||length!=file.Size||
                       Field(slice,"modified")!=file.Modified||Field(slice,"path")!=file.Path)
                        throw new IOException("原文件或偏移已改变，请刷新后重试。");
                    var bytes=Convert.FromBase64String(Field(slice,"data"));
                    if(bytes.Length>192*1024||bytes.Length>length-pos||(bytes.Length==0&&pos<length))
                        throw new IOException("文件分段长度异常。");
                    await sink.WriteAsync(bytes,0,bytes.Length);pos+=bytes.Length;progress(pos);
                    if(Field(slice,"eof")=="True"){
                        if(pos!=length)throw new IOException("读取未完成，未保存副本。");
                        break;
                    }
                    if(pos==length)throw new IOException("设备未确认文件结束。");
                }
                sink.Flush(true);
            }
            if(!active())throw new OperationCanceledException();
            File.Move(tmp,target);made=false;
        }finally{if(made)try{File.Delete(tmp);}catch{}}
    }
    async void BrowseApple(AppleItem d){
        if(d==null||d.Transferring)return;
        var input=d.Input;
        if(input?.Ready!=true||!input.CanHub){
            SelectApple(d);d.ControlNote="文件管理需要已配对的控制通道。请核对设备，在下方开启键鼠后打开文件管理。";PaintApple(d);return;
        }
        if(d.ReadingPower){Tell("请等待电量读取完成");return;}
        d.Transferring=true;
        var w=new Window{Title="文件管理 · "+d.Label+" · "+d.Link,Owner=Window,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Background=Color("#F2F6FC"),Width=760,Height=570,MinWidth=640,MinHeight=430,FontSize=14};
        bool active=true,loading=false;
        bool Current()=>active&&d.Input==input&&input.Ready&&iosList.ContainsKey(d.Key);
        w.Closed+=(s,e)=>active=false;
        var panel=new DockPanel{Margin=new Thickness(23)};
        w.Content=panel;
        var head=new StackPanel();DockPanel.SetDock(head,Dock.Top);panel.Children.Add(head);
        head.Children.Add(new TextBlock{Text=d.Label+"  ·  共享文稿",FontSize=22,FontWeight=FontWeights.Bold,Foreground=Color("#122748")});
        var apps=new ComboBox{Padding=new Thickness(10,7,10,7),Margin=new Thickness(0,16,0,8)};
        head.Children.Add(apps);
        var pathLabel=new TextBlock{TextTrimming=TextTrimming.CharacterEllipsis,FontSize=14,Foreground=Color("#355896"),Margin=new Thickness(0,3,0,10)};
        head.Children.Add(pathLabel);
        var footer=new StackPanel();DockPanel.SetDock(footer,Dock.Bottom);panel.Children.Add(footer);
        var msg=new TextBlock{Text="正在读取允许文件共享的应用…",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,13,0,10),Foreground=Color("#435C82")};
        var actions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
        footer.Children.Add(msg);footer.Children.Add(actions);
        var list=new ListBox{Padding=new Thickness(7),BorderBrush=Color("#D8E4F4")};
        list.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty,ScrollBarVisibility.Disabled);
        var itemStyle=new Style(typeof(ListBoxItem));itemStyle.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(10,8,10,8)));
        list.ItemContainerStyle=itemStyle;panel.Children.Add(list);
        string folder="",bundle=null;int moreAt=-1;
        Dictionary<string,object>[] choices=null;
        Button more=null,back=null,upload=null,open=null;
        more=CompanionButton("加载更多",()=>Load(folder,moreAt));
        back=CompanionButton("上一级",()=>Load(folder.Contains("/")?folder.Substring(0,folder.LastIndexOf('/')):"",0));
        var refresh=CompanionButton("刷新",()=>Load(folder,0));
        upload=CompanionButton("发送到此目录",Upload);
        open=CompanionButton("打开 / 保存到电脑",Open,true);
        foreach(var b in new[]{back,refresh,more,upload,open})actions.Children.Add(b);
        void Lock(bool busy){
            loading=busy;actions.IsEnabled=apps.IsEnabled=list.IsEnabled=!busy;
            more.Visibility=moreAt>=0?Visibility.Visible:Visibility.Collapsed;back.IsEnabled=folder.Length!=0;
            open.IsEnabled=list.SelectedItem!=null;upload.IsEnabled=bundle!=null&&pathLabel.Text!="";
        }
        async void Load(string path,int offset){
            if(loading||!Current()||apps.SelectedIndex<0||offset<0)return;
            Lock(true);
            if(offset==0){list.Items.Clear();moreAt=-1;pathLabel.Text="";bundle=null;}
            try{
                msg.Text="正在读取共享文稿…";
                var id=Field(choices[apps.SelectedIndex],"bundleId");
                var result=await input.Hub("list_dir",new{root="documents",bundleId=id,path,offset,limit=100});
                if(!Current())return;
                if(Field(result,"path")!=path)throw new IOException("设备返回的目录不匹配。");
                foreach(var entry in ((IEnumerable)result["entries"]).Cast<Dictionary<string,object>>()){
                    var row=ParseEntry(entry,path);if(row!=null)list.Items.Add(row);
                }
                folder=path;bundle=id;pathLabel.Text="文稿 / "+path;pathLabel.ToolTip=pathLabel.Text;
                moreAt=int.TryParse(Field(result,"nextOffset"),out int at)&&at>offset?at:-1;
                msg.Text="已列出 "+list.Items.Count+" 项。双击打开文件夹或将文件另存到电脑。";
            }catch(Exception ex){msg.Text=ex.GetBaseException().Message;}
            finally{Lock(false);}
        }
        async void Open(){
            if(loading||!Current()||!(list.SelectedItem is AppleEntry row))return;
            if(row.Folder){Load(row.Path,0);return;}
            var picker=new Microsoft.Win32.SaveFileDialog{Title="另存到电脑 · 不覆盖已有文件",OverwritePrompt=false};
            try{FileNames.Validate(row.Name,true);picker.FileName=row.Name;}catch{picker.FileName=ProductInfo.Name+"-export";}
            if(picker.ShowDialog(w)!=true||!Current())return;
            if(File.Exists(picker.FileName)){msg.Text="该文件已存在，请另选文件名。";return;}
            Lock(true);
            try{
                await SaveAppleFile(row,picker.FileName,pos=>input.Hub("read_file",new{root="documents",bundleId=bundle,
                    path=row.Path,offset=pos,length=192*1024}),Current,
                    pos=>msg.Text="已读取 "+FileNames.Units(pos)+" / "+FileNames.Units(row.Size));
                msg.Text="已按来源版本和长度核对并保存。";
            }catch(Exception ex){msg.Text=ex.GetBaseException().Message;}
            finally{Lock(false);}
        }
        async void Upload(){
            if(loading||!Current()||bundle==null)return;
            var picker=new Microsoft.Win32.OpenFileDialog{Title="发送到 "+d.Label+" · 文稿 / "+folder};
            if(picker.ShowDialog(w)!=true||!Current())return;
            Lock(true);bool sent=false;
            try{
                msg.Text="正在发送，设备上已有的同名文件将保留。";
                var commit=await input.Hub("upload_file",new{root="documents",path=folder,bundleId=bundle,sourcePath=picker.FileName});
                if(Field(commit,"status")!="imported"||!long.TryParse(Field(commit,"size"),out var length)||length!=new FileInfo(picker.FileName).Length)
                    throw new IOException("设备没有确认写入长度，请检查目标目录。");
                sent=true;
            }catch(Exception ex){msg.Text=ex.GetBaseException().Message;}
            finally{Lock(false);}
            if(sent&&Current())Load(folder,0);
        }
        list.MouseDoubleClick+=(s,e)=>Open();
        list.SelectionChanged+=(s,e)=>open.IsEnabled=list.SelectedItem!=null;
        apps.SelectionChanged+=(s,e)=>{folder="";Load("",0);};
        Lock(true);w.Show();
        try{
            var result=await input.Hub("shared_document_apps",new{});
            if(!Current())return;
            choices=((IEnumerable)result["apps"]).Cast<Dictionary<string,object>>().Where(x=>Field(x,"bundleId")!="").ToArray();
            apps.ItemsSource=choices.Select(x=>Field(x,"name")+"   ·   "+Field(x,"bundleId")).ToArray();
            Lock(false);
            if(choices.Length==0)msg.Text="设备未提供支持文件共享的应用。";
            else apps.SelectedIndex=0;
        }catch(Exception ex){msg.Text=ex.GetBaseException().Message;}
        finally{
            if(active){var end=new TaskCompletionSource<bool>();w.Closed+=(s,e)=>end.TrySetResult(true);await end.Task;}
            d.Transferring=false;PaintApple(d);
        }
    }
}
}
