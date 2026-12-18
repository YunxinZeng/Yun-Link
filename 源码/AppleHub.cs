using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using System.Collections;

namespace DroidDesk {
internal partial class Desk {
    void SetControlChoices(AppleItem d){
        var combo=Get<ComboBox>("IosTargets");
        if(d.Wireless){
            var candidates=paired.Where(x=>d.IsPad?!(x.productType??"").StartsWith("iPhone"):
                !(d.Product??"").StartsWith("iPhone")||!(x.productType??"").StartsWith("iPad")).ToArray();
            combo.ItemsSource=candidates;
            combo.SelectedItem=candidates.FirstOrDefault(x=>x.udid==d.Input?.Target.udid)??
                (candidates.Length==1&&!string.IsNullOrEmpty(d.Product)&&candidates[0].productType==d.Product?candidates[0]:null);
            if(candidates.Length==0&&paired.Length>0)d.ControlNote="没有匹配的控制目标。请用 USB 信任这台电脑，在驱动与键鼠设置中检查授权。";
        }else{
            combo.ItemsSource=AppleInput.Valid(d.Id)?new[]{new ApplePeer{udid=d.Id,productType=d.Product,name=d.Name,osVersion=d.Os,wired=true}}:new ApplePeer[0];
            if(combo.Items.Count>0)combo.SelectedIndex=0;
        }
    }
    async void FindApplePeers(){
        if(searching)return;
        searching=true;
        var item=SelectedApple;
        if(item!=null){item.ControlNote="";PaintApple(item);}
        try{
            paired=await Task.Run(AppleInput.Find);
            if(stopping)return;
            var d=SelectedApple;
            if(d==null)return;
            SetControlChoices(d);
            if(paired.Length==0&&d.Wireless)d.ControlNote="没有找到已配对的无线控制目标。请用 USB 信任这台电脑，确认开发者模式与无线同步已准备好。";
        }catch(Exception ex){if(item!=null)item.ControlNote=ex.GetBaseException().Message;}
        finally{searching=false;if(SelectedApple!=null)PaintApple(SelectedApple);}
    }
    void ToggleControl(AppleItem d){
        if(d==null)return;
        if(d.Input!=null&&!d.Input.IsClosed){
            if(d.Transferring){Tell("请等待文件传送结束");return;}
            d.Input.Dispose();d.Input=null;d.ControlNote="已停止键鼠控制";PaintApple(d);DrawList();return;
        }
        var peer=Get<ComboBox>("IosTargets").SelectedItem as ApplePeer;
        if(peer==null){d.ControlNote="请先选中控制目标";PaintApple(d);return;}
        if(iosList.Values.Any(p=>p!=d&&p.Input!=null&&!p.Input.IsClosed&&p.Input.Target.udid==peer.udid)){
            d.ControlNote="该控制目标已绑定另一个投屏窗口，请先在原窗口停止控制。";PaintApple(d);return;
        }
        if(MessageBox.Show(Window,"将「"+d.Label+"」的投屏窗口绑定到「"+peer.Display+"」？\n请确认这是同一台设备。键盘与鼠标操作会发送到该设备。关闭投屏或点击停止控制即可结束。",
            "确认本次键鼠控制",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        if(SelectedApple!=d)return;
        d.ControlNote="";
        AppleInput input=null;
        input=new AppleInput(peer,Window.Dispatcher,()=>{
            if(d.Input!=input||stopping)return;
            if(input.Ready){
                d.ControlNote="";
                if(!File.Exists(ApplePref(d))){
                    var match=AppleFrame.Default(peer.productType,d.IsPad);
                    if(match!=d.Model){d.Model=match;d.Finish=null;if(d==SelectedApple){SetModel(d);ApplyFrame(d,false);}}
                }
                RefreshBattery(d);
                d.Video?.Notify("键鼠已连接 · 右键管理 · F10 返回设备");
            }else d.ControlNote=input.State;
            PaintApple(d);DrawList();
        });
        d.Input=input;
        try{input.Start();}catch(Exception ex){input.Dispose();d.ControlNote=ex.Message;}
        PaintApple(d);
    }
    static Dictionary<string,object> Map(Dictionary<string,object> d,string k)=>d!=null&&d.TryGetValue(k,out var o)?o as Dictionary<string,object>:null;
    static string Field(Dictionary<string,object> d,string k)=>d!=null&&d.TryGetValue(k,out var o)?Convert.ToString(o):"";
    async void RefreshBattery(AppleItem d){
        if(d.Transferring||d.ReadingPower)return;
        d.ReadingPower=true;d.PowerAt=DateTime.UtcNow;
        try{
            string value="";
            if(d.Input?.Ready==true&&d.Input.CanHub){
                var input=d.Input;
                var info=await input.Hub("device_info",new{});
                if(input!=d.Input||!input.Ready)return;
                value=Field(Map(Map(info,"battery"),"values"),"BatteryCurrentCapacity");
            }else if(!d.Wireless&&AppleInput.Valid(d.Id)){
                string data=await Task.Run(()=>AppleInput.Query("--usb-health",new{udid=d.Id}));
                value=Field(new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(data),"percent");
            }
            d.Level=int.TryParse(value,out var level)&&level>=0&&level<=100?level:-1;
        }catch{d.Level=-1;}
        finally{d.ReadingPower=false;}
    }
    async void CopyApple(int action){
        var d=SelectedApple;var ctrl=d?.Input;if(ctrl?.Ready!=true)return;
        try{
            if(action==0){
                var payload=ClipboardLink.Take();
                if(payload==null)throw new IOException("请先复制文字或图片");
                if(payload[0]==2){
                    if(payload.Length-5>2800000)throw new IOException("该通道图片上限为 2,800,000 字节");
                    await ctrl.Clip("write_image","public.png:"+Convert.ToBase64String(payload,5,payload.Length-5).Replace('+','-').Replace('/','_'));
                }else await ctrl.Clip("write_clipboard",Encoding.UTF8.GetString(payload,5,payload.Length-5));
                d.ControlNote="已发送到设备剪贴板";
            }else{
                var value=await ctrl.Clip(action==2?"read_image":"read_clipboard");
                if(d!=SelectedApple||d.Input!=ctrl||!ctrl.Ready)return;
                if(String.IsNullOrEmpty(value))throw new IOException("设备剪贴板没有此类内容");
                if(action==1)ClipboardLink.Put(1,Encoding.UTF8.GetBytes(value));
                else{
                    int colon=value.IndexOf(':');
                    if(colon<=0)throw new IOException("图片格式不受支持");
                    var bytes=Convert.FromBase64String(value.Substring(colon+1).Replace('-','+').Replace('_','/'));
                    if(value.StartsWith("public.jpeg:")){
                        using(var image=new MemoryStream(bytes)){
                            var jpeg=new JpegBitmapDecoder(image,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None);
                            var frame=jpeg.Frames[0];
                            if((long)frame.PixelWidth*frame.PixelHeight>16777216)throw new IOException("图片过大");
                            var png=new PngBitmapEncoder();png.Frames.Add(frame);
                            using(var saved=new MemoryStream()){png.Save(saved);bytes=saved.ToArray();}
                        }
                    }else if(!value.StartsWith("public.png:"))throw new IOException("图片格式不受支持");
                    ClipboardLink.Put(2,bytes);
                }
                d.ControlNote="已复制到 Windows 剪贴板";
            }
        }catch(Exception ex){d.ControlNote=ex.GetBaseException().Message;}
        PaintApple(d);
    }
    string BallPref(AppleItem d)=>Path.Combine(Bridge.Wifi,"apple-ball-"+d.ProfileKey+".ini");
    void ToggleAppleBall(AppleItem d){
        if(d==null)return;
        if(d.Ball!=null){
            d.Ball.Close();d.Ball=null;
            if(File.Exists(BallPref(d)))File.WriteAllText(BallPref(d),"off");
        }else{
            var area=SystemParameters.WorkArea;
            Point pos=new Point(area.Right-185,area.Top+86+iosList.Values.Count(x=>x.Ball!=null)*84);
            if(File.Exists(BallPref(d))){
                var p=File.ReadAllLines(BallPref(d));
                if(p.Length==2&&int.TryParse(p[0],out int x)&&int.TryParse(p[1],out int y))pos=new Point(x,y);
            }
            Action<Point> moved=at=>{
                try{Directory.CreateDirectory(Bridge.Wifi);File.WriteAllLines(BallPref(d),new[]{((int)at.X).ToString(),((int)at.Y).ToString()});}
                catch{Tell("悬浮球位置未保存",true);}
            };
            d.Ball=new DeviceBall(true,pos,moved,()=>OpenVideo(d),paths=>SendApple(d,paths),()=>SelectApple(d),()=>ToggleAppleBall(d));
            d.Ball.ShortName=ShortTitle(d.Key,d.Label,true);
            d.Ball.UpdateApple(d.Label,d.Level,d.Input?.Ready==true);d.Ball.Show();moved(new Point(d.Ball.Left,d.Ball.Top));
        }
        PaintApple(d);RenderCompanions();
    }
    async void SendApple(AppleItem d,string[] paths){
        if(d==null||d.Transferring)return;
        var input=d.Input;
        if(input?.Ready!=true||!input.CanHub){SelectApple(d);d.ControlNote="先绑定已配对的设备并开启控制，才能访问该设备的共享应用。";PaintApple(d);return;}
        if(paths==null){
            var picker=new Microsoft.Win32.OpenFileDialog{Title="发送至 "+d.Label,Multiselect=true};
            if(picker.ShowDialog(Window)!=true)return;paths=picker.FileNames;
        }
        try{
            if(paths.Length==0||!paths.All(File.Exists))throw new IOException("苹果应用共享仅接收本机文件");
            if(d.ReadingPower)throw new IOException("正在获取电量，请稍后发送。");
            d.Transferring=true;d.ControlNote="正在读取允许文件共享的应用…";PaintApple(d);
            var result=await input.Hub("shared_document_apps",new{});
            var apps=((IEnumerable)result["apps"]).Cast<Dictionary<string,object>>().Where(x=>Field(x,"bundleId")!="").ToList();
            if(apps.Count==0)throw new IOException("没有支持文件共享的应用");
            var window=new Window{Owner=Window,Title="发送到 "+d.Label,WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize,SizeToContent=SizeToContent.Height,Width=430};
            var panel=new StackPanel{Margin=new Thickness(22)};window.Content=panel;
            var label=new TextBlock{Text="将 "+paths.Length+" 个文件发送到共享应用",FontSize=18,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,15)};
            panel.Children.Add(label);
            var combo=new ComboBox{ItemsSource=apps.Select(x=>Field(x,"name")+"  ·  "+Field(x,"bundleId")).ToArray(),SelectedIndex=0,Padding=new Thickness(7),Margin=new Thickness(0,0,0,12)};
            panel.Children.Add(combo);panel.Children.Add(CompanionButton("发送并保留同名文件",()=>{window.DialogResult=true;},true));
            if(window.ShowDialog()!=true){d.ControlNote="已取消发送";return;}
            string bundle=Field(apps[combo.SelectedIndex],"bundleId");
            for(int i=0;i<paths.Length;i++){
                if(d.Input!=input||!input.Ready)throw new IOException("设备连接已变化，请在设备确认文件。");
                d.ControlNote="正在发送 "+(i+1)+"/"+paths.Length;PaintApple(d);
                var committed=await input.Hub("upload_file",new{root="documents",path="",bundleId=bundle,sourcePath=paths[i]});
                if(Field(committed,"status")!="imported"||!long.TryParse(Field(committed,"size"),out var count)||count!=new FileInfo(paths[i]).Length)
                    throw new IOException("设备没有确认文件长度，请在目标应用检查。");
            }
            d.ControlNote="已发送 "+paths.Length+" 个文件，请在目标应用中核对。";
        }catch(Exception ex){d.ControlNote=ex.GetBaseException().Message;}
        finally{d.Transferring=false;PaintApple(d);Tell(d.ControlNote);}
    }
}
}
