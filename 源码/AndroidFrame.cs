using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Globalization;

namespace DroidDesk {
// Like AppleFrame, this represents only local presentation. It carries no
// connection address, trust record, calibration or input routing information.
internal sealed class AndroidFrame {
    public bool Enabled,Safe,FitScreen;
    public FrameModel Model;
    public Finish Color;
    static FrameModel[] source,choices;
    public static FrameModel[] Phones {
        get{
            var current=AppleFrame.Models;
            if(source!=current){
                choices=current.Where(m=>m.id=="iphone"||m.id.StartsWith("iphone-",StringComparison.Ordinal))
                    .OrderByDescending(m=>m.id=="iphone-17-pro")
                    .ThenByDescending(m=>Generation(m.name)).ThenBy(m=>m.name,StringComparer.Ordinal).ToArray();
                source=current;
            }
            return choices;
        }
    }
    static int Generation(string model){
        var words=model.Split(' ');
        if(words.Length<2)return 0;
        if(words[1].StartsWith("X",StringComparison.Ordinal))return 10;
        var digits=new string(words[1].TakeWhile(Char.IsDigit).ToArray());
        return int.TryParse(digits,out var n)?n:0;
    }

    internal static AndroidFrame Read(string file){
        string[] lines=null;
        try{
            if(File.Exists(file)&&new FileInfo(file).Length<1024)lines=File.ReadAllLines(file);
        }catch(Exception e)when(e is IOException||e is UnauthorizedAccessException){}
        var fields=lines?.Length==3?lines[0].Split(' '):null;
        // LD1 did not offer a ratio choice. Existing model, color and the
        // explicit clear-edges preference survive the new default.
        bool legacy=fields?.Length==10&&fields[0]=="LD1";
        bool valid=(legacy||fields?.Length==11&&fields[0]=="LD2")&&lines[1].Length<90&&lines[2].Length<90;
        var model=(valid?Phones.FirstOrDefault(m=>m.id==lines[1]):null)??Phones.FirstOrDefault();
        var colors=AppleFrame.Variants(model);
        var finish=(valid?colors.FirstOrDefault(c=>c.id==lines[2]):null)??colors.FirstOrDefault(c=>c.id==model?.defaultColorId)??colors.FirstOrDefault();
        var profile=new AndroidFrame{Model=model,Color=finish,Safe=valid&&fields[2]=="1",
            FitScreen=valid&&!legacy&&fields[3]=="1",Enabled=valid&&fields[1]=="1"&&finish!=null};
        if(valid&&!string.Equals(profile.Header(legacy),lines[0],StringComparison.Ordinal)){
            profile.Enabled=profile.Safe=profile.FitScreen=false;
        }
        return profile;
    }
    string Header(bool legacy=false){
        FrameBounds b=Color!=null&&Color.frameWidth>0?(FrameBounds)Color:Model;
        if(b==null||Color==null)return "LD2 0 0 0 0 0 0 0 0 0 none";
        return String.Format(CultureInfo.InvariantCulture,(legacy?"LD1":"LD2")+" {0} {1} "+
            (legacy?"":FitScreen?"1 ":"0 ")+"{2} {3} {4} {5} {6} {7} {8}",Enabled?1:0,Safe?1:0,
            b.frameWidth,b.frameHeight,b.screenX,b.screenY,b.screenWidth,b.screenHeight,Color.assetId);
    }
    public void Save(string file){
        if(Enabled&&(Color==null||Model==null||!File.Exists(ImeRelay.Player)))throw new IOException("缺少投屏组件或边框素材，请检查本机安装目录。");
        var dir=Path.GetDirectoryName(file);
        Directory.CreateDirectory(dir);
        var temp=Path.Combine(dir,"."+Guid.NewGuid().ToString("N")+".tmp");
        try{
            File.WriteAllLines(temp,new[]{Header(),Model?.id??"",Color?.id??""},new UTF8Encoding(false));
            if(File.Exists(file))File.Replace(temp,file,null);else File.Move(temp,file);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    public AppleFrame Preview()=>Model==null||Color==null?null:new AppleFrame(Model,Color);
    public string Description=>Enabled&&Model!=null&&Color!=null?Model.name+" · "+Color.Label:"无机身边框";
}

internal partial class Desk {
    AndroidFrame frameDraft;
    string frameTarget,heroFrameFile;
    bool choosingFrame,frameFromSettings;
    AppleFrame framePreview;
    static string AndroidFrameFile(Port port){
        // Verified hardware serial survives USB / wireless switching. Emulator
        // profiles use the local AVD identifier, never the transient TCP port.
        string id=port.Emulated&&!string.IsNullOrEmpty(port.Info.Avd)?"avd:"+port.Info.Avd:
            port.Info.Anonymous?"session:"+port.Key+"|"+port.Info.Boot:"serial:"+port.Key;
#if LINK_CHECK
        return Path.Combine(Bridge.Wifi,"qa-frame-"+System.Diagnostics.Process.GetCurrentProcess().Id+"-"+Digest(id)+".ini");
#else
        return Path.Combine(Bridge.Wifi,"android-frame-"+Digest(id)+".ini");
#endif
    }
    void SetupAndroidFrame(){
        On("FrameOptions",()=>Pane(6));
        On("FrameFromSettings",()=>{
            if(Route?.Ready!=true)return;
            frameFromSettings=true;
            Show("SettingsPane",false);Show("FramePane",true);
            Set("PaneTitle","投屏外观");PrepareAndroidFrame();Btn("ClosePane").Focus();
        });
        On("SaveFrame",()=>CommitAndroidFrame(false));
        On("ShowFramedMirror",()=>CommitAndroidFrame(true));
        On("StopFramedMirror",()=>{
            if(!SameFrameTarget())return;
            if(mirrors.TryGetValue(Route.Key,out var p)&&!p.HasExited&&p.MainWindowHandle!=IntPtr.Zero){
                if(!p.CloseMainWindow())Set("FrameStatus","请点击投屏窗口，按 Alt + F4 结束。");
            }
        });
        foreach(var name in new[]{"FrameModels","FrameColors"}){
            var c=Get<ComboBox>(name);
            c.PreviewMouseWheel+=(s,e)=>{
                if(c.IsDropDownOpen)return;
                e.Handled=true;var pane=Get<ScrollViewer>("FramePane");
                pane.ScrollToVerticalOffset(pane.VerticalOffset-e.Delta*.55);
            };
        }
        Get<ComboBox>("FrameModels").SelectionChanged+=(s,e)=>{
            if(choosingFrame||frameDraft==null||!(Get<ComboBox>("FrameModels").SelectedItem is FrameModel m))return;
            frameDraft.Model=m;frameDraft.Enabled=true;FillColors();UpdateFramePreview();
        };
        Get<ComboBox>("FrameColors").SelectionChanged+=(s,e)=>{
            if(choosingFrame||frameDraft==null||!(Get<ComboBox>("FrameColors").SelectedItem is Finish c))return;
            frameDraft.Color=c;frameDraft.Enabled=true;UpdateFramePreview();
        };
        Get<CheckBox>("FrameEnabled").Click+=(s,e)=>{
            if(frameDraft==null)return;
            frameDraft.Enabled=Get<CheckBox>("FrameEnabled").IsChecked==true;UpdateFramePreview();
        };
        foreach(var id in new[]{"FitBody","FitScreen"}){
            Get<RadioButton>(id).Checked+=(s,e)=>{
                if(choosingFrame||frameDraft==null)return;
                frameDraft.FitScreen=id=="FitScreen";
                PaintDraft();UpdateFrameHelp();
            };
        }
        Get<CheckBox>("FrameSafe").Click+=(s,e)=>{
            if(frameDraft==null)return;
            frameDraft.Safe=Get<CheckBox>("FrameSafe").IsChecked==true;
            PaintDraft();UpdateFrameHelp();
        };
    }
    void DismissPane(){
        if(!frameFromSettings){Close();return;}
        // Return to the unchanged settings draft, including unsaved quality and audio.
        frameFromSettings=false;
        Show("FramePane",false);Show("SettingsPane",true);
        frameDraft=null;frameTarget=null;framePreview=null;PaintFrameArt("Draft",null);
        Set("PaneTitle","投屏设置");Btn("FrameFromSettings").Focus();
    }
    bool SameFrameTarget(){
        if(Route==null||!Route.Ready||frameTarget!=AndroidFrameFile(Route)){
            Set("FrameStatus","所选设备已离线或切换。请关闭后从原设备重新打开。");return false;
        }
        return true;
    }
    void PrepareAndroidFrame(){
        if(Route==null){Close();Tell("请先选中一台已连接的安卓设备",true);return;}
        frameTarget=AndroidFrameFile(Route);
        frameDraft=AndroidFrame.Read(frameTarget);
        Set("FrameDevice",current.Label+"  ·  "+RouteName(Route)+(Route.Info.Size=="—"?"":"  ·  "+Route.Info.Size));
        choosingFrame=true;
        try{
            var box=Get<ComboBox>("FrameModels");box.ItemsSource=AndroidFrame.Phones;box.SelectedItem=frameDraft.Model;
            Get<RadioButton>(frameDraft.FitScreen?"FitScreen":"FitBody").IsChecked=true;
            Get<CheckBox>("FrameSafe").IsChecked=frameDraft.Safe;
        }finally{choosingFrame=false;}
        FillColors();UpdateFramePreview();
        Get<ScrollViewer>("FramePane").ScrollToTop();
    }
    void FillColors(){
        var colors=AppleFrame.Variants(frameDraft.Model);
        frameDraft.Color=colors.FirstOrDefault(c=>c.id==frameDraft.Color?.id)??
            colors.FirstOrDefault(c=>c.id==frameDraft.Model?.defaultColorId)??colors.FirstOrDefault();
        choosingFrame=true;
        try{
            var c=Get<ComboBox>("FrameColors");c.ItemsSource=colors;c.SelectedItem=frameDraft.Color;
        }finally{choosingFrame=false;}
    }
    void PaintDraft(){
        PaintFrameArt("Draft",framePreview,frameDraft.Safe,frameDraft.FitScreen,Route?.Info.Size);
    }
    // Use the same three slices as phone_frame.c for both the model and its
    // screen mask. Scaling the entire PNG would distort its camera and corners.
    static ImageSource SliceFrame(ImageSource source,double width,double height,double newHeight,double top,double bottom){
        if(Math.Abs(height-newHeight)<.01)return source;
        double[] src={0,top,height-bottom,height},dst={0,top,newHeight-bottom,newHeight};
        var strips=new DrawingGroup();
        RenderOptions.SetEdgeMode(strips,EdgeMode.Aliased);
        using(var dc=strips.Open()){
            for(int i=0;i<3;i++){
                if(src[i+1]<=src[i]||dst[i+1]<=dst[i])continue;
                var brush=new ImageBrush(source){ViewboxUnits=BrushMappingMode.RelativeToBoundingBox,
                    Viewbox=new Rect(0,src[i]/height,1,(src[i+1]-src[i])/height),Stretch=Stretch.Fill};
                dc.DrawRectangle(brush,null,new Rect(0,dst[i],width,dst[i+1]-dst[i]));
            }
        }
        var image=new DrawingImage(strips);image.Freeze();return image;
    }
    static double DeviceAspect(string size){
        var parts=(size??"").Split('×');
        if(parts.Length!=2||!int.TryParse(parts[0],out var w)||!int.TryParse(parts[1],out var h)||w<=0||h<=0)return 0;
        return Math.Max(w,h)/(double)Math.Min(w,h);
    }
    void PaintFrameArt(string prefix,AppleFrame art,bool safe=false,bool fitScreen=false,string size=null){
        var glass=Get<System.Windows.Shapes.Rectangle>(prefix+"Glass");
        var photo=Get<Image>(prefix+"Art");
        var grid=Get<Grid>(prefix+"Picture");
        var backdrop=Get<System.Windows.Shapes.Rectangle>(prefix+"Backing");
        backdrop.Visibility=safe&&art!=null?Visibility.Visible:Visibility.Collapsed;
        if(art==null){
            backdrop.OpacityMask=null;
            grid.Width=1206;grid.Height=2622;
            photo.Source=null;glass.Margin=new Thickness(0);glass.OpacityMask=null;glass.RadiusX=glass.RadiusY=65;
        }else{
            var b=art.Bounds;
            var guard=safe?art.SafeEdges():new Thickness();
            double ratio=DeviceAspect(size);
            double width=b.screenWidth-guard.Left-guard.Right;
            double liveHeight=b.screenHeight-guard.Top-guard.Bottom;
            double height=b.frameHeight;
            if(fitScreen&&ratio>0){
                height+=width*ratio-liveHeight;
                liveHeight=width*ratio;
            }
            double cap=Math.Min(b.frameHeight*.23,Math.Min(height*.32,b.screenWidth*.40));
            grid.Width=b.frameWidth;grid.Height=height;
            photo.Source=SliceFrame(art.Art,b.frameWidth,b.frameHeight,height,cap,cap);
            glass.RadiusX=glass.RadiusY=0;
            var margin=new Thickness(b.screenX,b.screenY,b.frameWidth-b.screenX-b.screenWidth,b.frameHeight-b.screenY-b.screenHeight);
            backdrop.Margin=margin;
            var mask=new ImageBrush(SliceFrame(art.Mask,b.screenWidth,b.screenHeight,height-margin.Top-margin.Bottom,
                Math.Max(0,cap-margin.Top),Math.Max(0,cap-margin.Bottom)));
            backdrop.OpacityMask=safe?mask:null;
            glass.OpacityMask=safe?null:mask;
            if(safe){
                double w=ratio>0?Math.Min(width,liveHeight/ratio):width;
                double dx=(width-w)/2,dy=ratio>0?(liveHeight-w*ratio)/2:0;
                margin=new Thickness(margin.Left+guard.Left+dx,margin.Top+guard.Top+dy,
                    margin.Right+guard.Right+dx,margin.Bottom+guard.Bottom+dy);
            }
            glass.Margin=margin;
        }
    }
    void UpdateFrameHelp(){
        bool supported=File.Exists(ImeRelay.Player)&&frameDraft.Color!=null;
        Get<CheckBox>("FrameEnabled").IsEnabled=supported;
        Get<Border>("FrameMode").IsEnabled=Get<CheckBox>("FrameSafe").IsEnabled=frameDraft.Enabled&&supported;
        Get<ComboBox>("FrameColors").IsEnabled=frameDraft.Color!=null;
        Set("FrameStatus",!supported?"缺少本机边框素材或 Yun Link 投屏组件，仍可使用无边框投屏。":
            !frameDraft.Enabled?"勾选开关或选择机型即可启用。":
            frameDraft.Safe?"保留完整画面，开孔和圆角处会有黑边。":
            frameDraft.FitScreen?"保持安卓原比例，机身随画面伸缩。圆角和开孔会遮住部分画面。":
            "画面拉伸至铺满内屏，四角按机身圆角裁切。开孔会遮住部分画面。");
        RefreshFrameSession();
    }
    void UpdateFramePreview(){
        if(!File.Exists(ImeRelay.Player)||frameDraft.Color==null)frameDraft.Enabled=false;
        try{
            framePreview=frameDraft.Enabled?frameDraft.Preview():null;
            PaintDraft();
            Get<CheckBox>("FrameEnabled").IsChecked=frameDraft.Enabled;
            Set("DraftCaption",frameDraft.Description);
            UpdateFrameHelp();
        }catch(Exception ex){
            framePreview=null;Set("FrameStatus","此机身素材无法读取，请改选其他机型。"+ex.Message);
            Btn("SaveFrame").IsEnabled=Btn("ShowFramedMirror").IsEnabled=false;
        }
    }
    void RefreshFrameSession(){
        if(frameDraft==null||!Get<ScrollViewer>("FramePane").IsVisible)return;
        bool valid=SameFrameTarget();
        bool active=valid&&mirrors.TryGetValue(Route.Key,out var child)&&!child.HasExited;
        Show("StopFramedMirror",active);
        Show("ShowFramedMirror",!frameFromSettings);
        Btn("SaveFrame").Content=frameFromSettings?"保存外观并返回":"保存外观";
        Btn("ShowFramedMirror").Content=active?"保存并查看":"保存并投屏";
        Btn("SaveFrame").IsEnabled=Btn("ShowFramedMirror").IsEnabled=valid&&(!frameDraft.Enabled||framePreview!=null);
    }
    void CommitAndroidFrame(bool project){
        if(frameDraft==null||!SameFrameTarget())return;
        if(frameDraft.Enabled&&framePreview==null)return;
        try{frameDraft.Save(frameTarget);}
        catch(Exception ex){Set("FrameStatus","未能保存，请检查目录权限。"+ex.GetBaseException().Message);return;}
        var target=Route;
        var desc=frameDraft.Description;
        bool active=mirrors.TryGetValue(target.Key,out var child)&&!child.HasExited;
        heroFrameFile=null;
        DismissPane();PaintAndroidFrame(target);
        if(project&&!active)Mirror(pinned:target);
        else{
            if(project)RevealMirror(child);
            Tell("已保存本机投屏外观  ·  "+desc+(active?"  ·  当前投屏将自动更新":""));
        }
    }
    void PaintAndroidFrame(Port port){
        var file=AndroidFrameFile(port);
        string key=file+"|"+port.Info.Size;
        if(heroFrameFile==key)return;
        var profile=AndroidFrame.Read(file);
        heroFrameFile=profile.Model==null?null:key;
        AppleFrame art=null;
        try{if(profile.Enabled)art=profile.Preview();}
        catch(Exception){Tell("无法读取所选边框，请重新选择投屏外观",true);}
        PaintFrameArt("HeroFrame",art,profile.Safe,profile.FitScreen,port.Info.Size);
        Show("HeroFrameView",art!=null);
        Show("DeviceArt",art==null);
        Btn("FrameOptions").ToolTip="投屏外观 · "+profile.Description;
        Set("SettingsFrameName",profile.Description+(!profile.Enabled?"":profile.FitScreen?" · 边框适配画面":" · 画面适配机身"));
    }
}
}
