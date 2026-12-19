// Compiled only by Build.ps1 -LinkCheck. Exercise the same WPF controls and
// profile reader as the production process; no user profile writes in this test.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace DroidDesk {
internal partial class Desk {
    internal async Task CheckAndroidFrame(string dir){
        timer.Stop();appleTick.Stop();
        while(refreshingApple||polling)await Task.Delay(100);
        timer.Stop();appleTick.Stop();
        // The public screenshot must contain the test emulator alone.
        UpdateApple(new AppleCore.DeviceInfo[0],false);
        var device=data.Devices.Single(d=>d.Ready&&d.Info.Avd=="Android17");
        data.Devices=new System.Collections.Generic.List<Device>{device};
        selected=device.Id;Draw();
        void Click(string id){
            Window.UpdateLayout();var b=Btn(id);
            Assert(b.IsEnabled&&b.IsVisible,"available "+id);
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Window.UpdateLayout();
        }
        void Toggle(string id){
            Window.UpdateLayout();var box=Get<CheckBox>(id);
            Assert(box.IsEnabled&&box.IsVisible,"available "+id);
            box.IsChecked=box.IsChecked!=true;box.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        }
        void Shot(string name)=>CaptureUI((FrameworkElement)Window.Content,Path.Combine(dir,name+".png"));
        var version=System.Diagnostics.FileVersionInfo.GetVersionInfo(typeof(Desk).Assembly.Location).ProductVersion;
        Assert(typeof(Desk).Assembly.GetName().Version.ToString(3)==ProductInfo.NumericVersion&&version==ProductInfo.Version&&
            Window.Title=="Yun Link  ·  "+version&&Txt("ProductTitle").Text=="Yun Link"&&
            Txt("Edition").Text.EndsWith(version)&&Txt("AboutProduct").Text.StartsWith("Yun Link "+version+" "),
            "panel, window, about and assembly use the same release identity");
        Assert(ProductInfo.ReleaseApi=="https://api.github.com/repos/YunxinZeng/Yun-Link/releases/latest"&&
            ProductInfo.Releases=="https://github.com/YunxinZeng/Yun-Link/releases/latest","release API and page target Yun Link");
        var file=AndroidFrameFile(Route);
        Assert(!File.Exists(file),"isolated frame preference");
        var models=AndroidFrame.Phones;
        Console.WriteLine("iPhone layouts="+models.Length+", finishes="+models.Sum(m=>AppleFrame.Variants(m).Length));
        Assert(models.Length>0&&models.All(m=>m.id.StartsWith("iphone")),"only phone artwork offered");
        var wifi=new Port{Address="test-only",Wifi=true,Status="device",Info=new Info{Serial="test-device",RawSerial="test-device"}};
        var usb=new Port{Address="usb-test",Status="device",Info=wifi.Info};
        Assert(AndroidFrameFile(wifi)==AndroidFrameFile(usb)&&AndroidFrameFile(wifi)!=file,"same identity on USB/Wi-Fi, distinct from emulator");
        Window.Width=980;Window.Height=670;await Task.Delay(250);
        Shot("home-plain");
        Click("FrameOptions");
        Assert(!frameDraft.Enabled&&!frameDraft.Safe&&frameDraft.Model.id=="iphone-17-pro","new device starts without a shell");
        Assert(!Get<Border>("FrameMode").IsEnabled,"ratio selector unavailable without a shell");
        Toggle("FrameEnabled");
        Assert(Get<RadioButton>("FitBody").IsChecked==true&&!frameDraft.FitScreen&&!frameDraft.Safe,"new frames fit the stock iPhone with masked corners");
        var shape=Get<Grid>("DraftPicture");
        Assert(shape.Width==1350&&shape.Height==2760,"stock 17 Pro is not elongated");
        Assert(AppleFrame.Variants(frameDraft.Model).Length==3&&frameDraft.Color.id=="cosmic-orange","17 Pro palette and default");
        await Task.Delay(120);Shot("frame-picker");
        double actual=DeviceAspect(Route.Info.Size);
        Assert(actual>1&&Get<RadioButton>("FitScreen").IsEnabled,"available Android screen aspect");
        Get<RadioButton>("FitScreen").IsChecked=true;
        Assert(frameDraft.FitScreen&&Math.Abs(shape.Height-(2760-2622+1206*actual))<.01,"stretched bezel matches the device display");
        await Task.Delay(120);Shot("frame-fit-screen");
        Get<RadioButton>("FitBody").IsChecked=true;
        Assert(!frameDraft.FitScreen&&shape.Height==2760,"fixed body can be restored instantly");
        var colorArt=framePreview.Art;
        Get<RadioButton>("FitScreen").IsChecked=true;
        Assert(framePreview.Art==colorArt,"switch ratio without decoding another image");
        var colors=Get<ComboBox>("FrameColors");
        colors.SelectedIndex=1;Toggle("FrameSafe");
        Assert(frameDraft.Enabled&&frameDraft.Color.id=="deep-blue"&&frameDraft.Safe,"deep blue with clear edges");
        Click("SaveFrame");
        Assert(File.ReadAllLines(file)[0]=="LD2 1 1 1 1350 2760 72 69 1206 2622 iphone-17-pro-deep-blue","saved renderer parameters");
        Assert(!AndroidFrame.Read(AndroidFrameFile(wifi)).Enabled,"no profile leak to second device");
        Assert(Txt("SettingsFrameName").Text.Contains("边框适配画面"),"settings summarize the active ratio");
        Shot("home-blue");
        Click("Options");
        var audioBox=Get<CheckBox>("Audio");audioBox.IsChecked=audioBox.IsChecked!=true;
        bool audioDraft=audioBox.IsChecked==true;
        Click("FrameFromSettings");
        Assert(frameDraft.Color.id=="deep-blue"&&frameDraft.Safe&&frameDraft.FitScreen&&Get<RadioButton>("FitScreen").IsChecked==true,"reopen ratio and colors from projection settings");
        Get<RadioButton>("FitBody").IsChecked=true;
        Get<ComboBox>("FrameModels").SelectedItem=models.Single(m=>m.id=="iphone-15");
        Assert(AppleFrame.Variants(frameDraft.Model).Contains(frameDraft.Color),"repopulate valid finishes on model change");
        await Task.Delay(130);Shot("frame-other");
        Click("ClosePane");
        Assert(Get<DockPanel>("SettingsPane").IsVisible&&(audioBox.IsChecked==true)==audioDraft&&AndroidFrame.Read(file).Color.id=="deep-blue","cancel preserves profile and previous settings draft");
        Click("ClosePane");Click("FrameOptions");
        Assert(frameDraft.Color.id=="deep-blue"&&frameDraft.FitScreen,"dismissed ratio and color edits not applied");
        var before=File.ReadAllText(file);
        current=new Device{Id="test-device",Links=new System.Collections.Generic.List<Port>{wifi}};
        RefreshFrameSession();
        Assert(!Btn("SaveFrame").IsEnabled&&!Btn("ShowFramedMirror").IsEnabled,"cannot save to changed device");
        Assert(File.ReadAllText(file)==before,"old profile unchanged");
        current=device;RefreshFrameSession();Toggle("FrameEnabled");Click("SaveFrame");
        Assert(!AndroidFrame.Read(file).Enabled&&Get<Viewbox>("DeviceArt").IsVisible,"turn off and restore Android illustration");
        File.WriteAllText(file,"LD1 1 0 1350 2760 72 69 1206 2622 ../bogus\niphone-17-pro\ncosmic-orange\n");
        Assert(!AndroidFrame.Read(file).Enabled,"reject invalid asset profile");
        File.WriteAllText(file,"LD1 1 1 1350 2760 72 69 1206 2622 iphone-17-pro-deep-blue\niphone-17-pro\ndeep-blue\n");
        var migrated=AndroidFrame.Read(file);
        Assert(migrated.Enabled&&migrated.Safe&&!migrated.FitScreen&&migrated.Color.id=="deep-blue","previous profile keeps artwork and clear edges, new ratio defaults to body");
        migrated.Save(file);
        Assert(File.ReadLines(file).First().StartsWith("LD2 1 1 0 "),"save legacy as new ratio format");
        File.WriteAllText(file,"LD2 1 1 2 1350 2760 72 69 1206 2622 iphone-17-pro-deep-blue\niphone-17-pro\ndeep-blue\n");
        Assert(!AndroidFrame.Read(file).Enabled,"reject unsupported ratio option");
        File.Delete(file);
        Window.Width=1100;Window.Height=759;await Task.Delay(110);
        Click("FrameOptions");Toggle("FrameEnabled");
        Get<ComboBox>("FrameColors").SelectedIndex=2;Toggle("FrameSafe");
        Assert(Get<RadioButton>("FitBody").IsChecked==true&&shape.Height==2760,"safe mode retains chosen body aspect");
        Shot("frame-safe");
        Click("SaveFrame");
        var psi=new ProcessStartInfo("scrcpy.exe",""){UseShellExecute=false};
        ImeRelay.Configure(psi,true,false,file);
        Assert(psi.FileName==ImeRelay.Player&&psi.EnvironmentVariables["LINKDESK_FRAME_SETTINGS"]==file&&psi.EnvironmentVariables["LINKDESK_NR"]==null&&!psi.Arguments.Contains("hwdec"),"hardware decoder stays enabled");
        if(ImeRelay.NeuralReady){
            ImeRelay.Configure(psi,true,true,file);
            Assert(psi.EnvironmentVariables["LINKDESK_FRAME_SETTINGS"]==file&&psi.EnvironmentVariables["LINKDESK_NR"]=="1","NR and artwork coexist");
        }else{
            bool refused=false;
            try{ImeRelay.Configure(psi,true,true,file);}catch(IOException e){refused=e.Message.Contains("DLSS-NR");}
            Assert(refused&&psi.EnvironmentVariables["LINKDESK_NR"]==null,"missing model clearly reported without enabling NR");
        }
        File.Delete(file);
    }
}
}
