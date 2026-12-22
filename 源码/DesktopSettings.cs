// Per-device virtual desktop preferences. Never write the phone's wm size.
using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Threading.Tasks;

namespace DroidDesk {
internal partial class Desk {
    Port desktopTarget;
    string actualDesktop="";
    bool fillingDesktop;
    static string DesktopFile(Port p){
        var id=p.Emulated&&!string.IsNullOrEmpty(p.Info.Avd)?"avd:"+p.Info.Avd:
            p.Info.Anonymous?"session:"+p.Key+"|"+p.Info.Boot:"serial:"+p.Key;
#if LINK_CHECK
        return Path.Combine(Bridge.Wifi,"qa-desktop-"+System.Diagnostics.Process.GetCurrentProcess().Id+"-"+Digest(id)+".ini");
#else
        return Path.Combine(Bridge.Wifi,"virtual-desktop-"+Digest(id)+".ini");
#endif
    }
    static DesktopSize SavedDesktop(Port p){
        try{
            var path=DesktopFile(p);
            if(File.Exists(path))return DesktopSize.Parse(File.ReadAllText(path).Trim())??DesktopSize.Default;
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return DesktopSize.Default;
    }
    WirelessDesktop RunningDesktop(Port p){
        if(p==null||!pcDesktops.TryGetValue(p.Key,out var active)||!active.Running)return null;
        return active;
    }
    bool DesktopSelected(Port p)=>p?.Ready==true&&p.Same(p.Wifi?current?.Wireless:current?.Wired);
    void SetupDesktop(){
        On("WirelessDesktopButton",()=>WirelessDock(current?.Wireless));
        On("UsbDesktopButton",()=>WirelessDock(current?.Wired));
        On("WirelessDesktopOptions",()=>OpenDesktopOptions(current?.Wireless));
        On("UsbDesktopOptions",()=>OpenDesktopOptions(current?.Wired));
        On("PcDefault",()=>FillDesktop(DesktopSize.Default));
        On("PcSave",()=>SaveDesktop(false));
        On("PcLaunch",()=>SaveDesktop(true));
        On("PcSwap",()=>{
            var width=Get<TextBox>("PcWidth");var height=Get<TextBox>("PcHeight");
            var old=width.Text;width.Text=height.Text;height.Text=old;
        });
        foreach(var id in new[]{"PcWide","PcTablet","PcUltra","PcClassic","PcPortrait"}){
            var button=Btn(id);
            On(id,()=>{
                var values=button.Tag.ToString().Split('x');
                Get<TextBox>("PcWidth").Text=values[0];Get<TextBox>("PcHeight").Text=values[1];
            });
        }
        foreach(var id in new[]{"PcWidth","PcHeight","PcDpi"})Get<TextBox>(id).TextChanged+=(s,e)=>PreviewDesktop();
        foreach(var id in new[]{"PcFlex","PcFixed"})Get<RadioButton>(id).Checked+=(s,e)=>PreviewDesktop();
    }
    void DesktopButtons(){
        void Row(string prefix,Port route){
            var session=RunningDesktop(route);
            Set(prefix+"DesktopLabel",session==null?"虚拟桌面":"查看桌面");
            Btn(prefix+"DesktopButton").IsEnabled=Btn(prefix+"DesktopOptions").IsEnabled=!busy&&route?.Ready==true;
            Btn(prefix+"DesktopButton").ToolTip=session==null?
                "一键创建独立安卓桌面，投屏并用键鼠控制。通过 ADB 启用平板外屏控制，关闭窗口后可从底座菜单停止服务。":
                "唤回该设备已有的虚拟桌面。窗口边缘可拖动，左 Alt + F 切换全屏。";
        }
        Row("Wireless",current?.Wireless);Row("Usb",current?.Wired);
        if(Open&&Get<DockPanel>("PcPane").IsVisible&&desktopTarget!=null)PreviewDesktop();
    }
    async void OpenDesktopOptions(Port target){
        if(busy||pairBusy)return;
        if(!DesktopSelected(target)){Tell("设备已改变，请重新选择。",true);return;}
        Pane(8);
        desktopTarget=target;
        actualDesktop="";
        Get<ScrollViewer>("PcScroll").ScrollToTop();
        var saved=SavedDesktop(target);
        FillDesktop(saved);
        var active=RunningDesktop(target);
        if(active==null)return;
        // Read only the confirmed live ID. Never overwrite a size already edited by the user.
        string measured;
        try{measured=await Task.Run(()=>active.ReadSize());}
        catch(Exception){return;}
        if(desktopTarget!=target||!DesktopSelected(target)||active!=RunningDesktop(target)||!Open)return;
        var actual=DesktopSize.Parse(measured+"/"+saved.Dpi+(saved.Flex?"":"/fixed"));
        if(actual==null)return;
        actualDesktop="  ·  当前 "+measured.Replace("x"," × ");
        if(ReadDesktop()?.ToString()==saved.ToString())FillDesktop(actual);
        else PreviewDesktop();
    }
    void FillDesktop(DesktopSize size){
        fillingDesktop=true;
        try{
            Get<TextBox>("PcWidth").Text=size.Width.ToString();
            Get<TextBox>("PcHeight").Text=size.Height.ToString();
            Get<TextBox>("PcDpi").Text=size.Dpi.ToString();
            Get<RadioButton>(size.Flex?"PcFlex":"PcFixed").IsChecked=true;
        }finally{fillingDesktop=false;}
        PreviewDesktop();
    }
    DesktopSize ReadDesktop()=>DesktopSize.Parse(Get<TextBox>("PcWidth").Text.Trim()+"x"+
        Get<TextBox>("PcHeight").Text.Trim()+"/"+Get<TextBox>("PcDpi").Text.Trim()+
        (Get<RadioButton>("PcFlex").IsChecked==true?"":"/fixed"));
    void PreviewDesktop(){
        if(fillingDesktop||desktopTarget==null)return;
        var size=ReadDesktop();
        var active=RunningDesktop(desktopTarget);
        var valid=DesktopSelected(desktopTarget);
        var figure=Get<Border>("PcFigure");
        var status=Txt("PcHint");
        Btn("PcLaunch").IsEnabled=Btn("PcSave").IsEnabled=valid&&size!=null&&!busy;
        Btn("PcLaunch").Content=active==null?"保存并创建":"保存并调整窗口";
        Set("PcRoute",RouteName(desktopTarget)+"   /   "+(active==null?"新建桌面":
            (active.Initial.Flex?"跟随窗口":"固定桌面")+actualDesktop));
        Set("PcSizeName",size==null?"检查尺寸":size.Width+" × "+size.Height);
        Set("PcAspect",size==null?"宽、高与密度使用正整数":size.Aspect+"    ·    "+size.Dpi+" dpi");
        figure.Opacity=size==null?.36:1;
        if(size!=null){
            double scale=Math.Min(132.0/size.Width,75.0/size.Height);
            figure.Width=Math.Max(12,Math.Round(size.Width*scale));
            figure.Height=Math.Max(10,Math.Round(size.Height*scale));
        }
        status.Foreground=Color(!valid||size==null?"#B64032":"#486585");
        if(!valid){status.Text="此设备已断开或被切换，请关闭并重新选择。";return;}
        if(size==null){status.Text="宽、高与密度请填写 1 至 65535 之间的整数。";return;}
        if(active!=null){
            status.Text=(active.Initial.Flex?"本次窗口与安卓桌面同步调整。":"本次只调整窗口，桌面分辨率保持固定。")+
                "模式与密度在下次创建时生效。";
        }else{
            status.Text=size.Flex?"拖动窗口边缘，安卓桌面同步改变大小和比例。实际尺寸由屏幕与编码器决定。":
                "拖动窗口只缩放画面，保持桌面比例。窗口比例不同时会留黑边。";
        }
    }
    void SaveDesktop(bool apply){
        var target=desktopTarget;
        var size=ReadDesktop();
        if(!DesktopSelected(target)||size==null||busy){PreviewDesktop();return;}
        var active=RunningDesktop(target);
        try{
            Directory.CreateDirectory(Bridge.Wifi);
            File.WriteAllText(DesktopFile(target),size.ToString());
        }catch(Exception ex)when(ex is IOException||ex is UnauthorizedAccessException){
            Set("PcHint","无法保存尺寸，请检查本地目录是否可写。");return;
        }
        if(apply&&active!=null){
            try{active.ResizeWindow(size.Width,size.Height);}
            catch(IOException e){Set("PcHint","偏好已保存。"+e.Message);return;}
        }
        Close();
        if(!apply){Tell("已保存虚拟桌面设置，下次创建时生效。");return;}
        if(active==null){WirelessDock(target);return;}
        RevealMirror(active.Window);
        Tell(active.Initial.Flex?"已调整窗口，安卓将按编码器支持的尺寸适配。":"已调整投屏窗口，固定桌面保持原分辨率。");
    }
}
}
