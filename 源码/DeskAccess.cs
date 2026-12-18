using System;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.IO;
using System.Windows.Media.Imaging;
using QRCoder;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace DroidDesk {
internal partial class Desk {
    Port accessWifi, accessRoute;
    DeskListener listener;
    readonly DispatcherTimer streamTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(500)};
    bool changing,qrShowing,armed;
    DateTime grantExpiry;
    string granted;
    DeskListener.Media media;
    bool HasPermission {get{return !string.IsNullOrEmpty(granted);}}
    void PaintShare(){
        var target=Get<ComboBox>("TrustedList").SelectedItem as DeskListener.Client;
        var sharing=media!=null&&media.running;
        Get<ComboBox>("TrustedList").IsEnabled=!HasPermission;
        Btn("ShareDesktop").Content=sharing?"停止共享":HasPermission?"取消授权":"允许本次共享";
        Btn("ShareDesktop").IsEnabled=!changing&&(HasPermission||target!=null&&!armed);
        Show("ShareArea",listener!=null&&!changing&&(HasPermission||clientCount>0&&requestId==null));
        Set("ShareTitle",(sharing?"正在共享":HasPermission?"等待连接":"桌面共享")+"   ·   "+(target?.name??"请选择设备"));
        Set("ShareStatus",HasPermission&&!sharing?"请在 "+Math.Max(0,(int)Math.Ceiling((grantExpiry-DateTime.UtcNow).TotalSeconds))+" 秒内从这台设备点「连接电脑桌面」。":
            media!=null?media.Describe():armed?"请先取消单帧试编授权。":"仅对所选设备生效，结束后再次连接需重新授权。");
    }
    string requestId,clientKey,message;
    int clientCount;
    string lastMetrics;
    void ReturnToAccess(){
        Show("StreamQRPane",false);Get<Image>("StreamQR").Source=null;qrShowing=false;
        if(Open&&Txt("PaneTitle").Text=="跨端协同")Show("AccessPane",true);
    }
    void HideInvite(){
        if(!qrShowing)return;
        ReturnToAccess();
    }
    void ShowInvite(){
        if(listener==null||changing||qrShowing||!Open)return;
        var code="androiddesk://connect?address="+listener.Address;
        using(var g=new QRCodeGenerator())
        using(var q=g.CreateQrCode(code,QRCodeGenerator.ECCLevel.M))
        using(var png=new PngByteQRCode(q))
        using(var mem=new MemoryStream(png.GetGraphic(7,true))){
            var img=new BitmapImage();img.BeginInit();img.CacheOption=BitmapCacheOption.OnLoad;img.StreamSource=mem;img.EndInit();img.Freeze();
            Get<Image>("StreamQR").Source=img;
        }
        qrShowing=true;Show("AccessPane",false);Show("StreamQRPane",true);
    }
    static bool LocalIP(IPAddress a){
        if(a.AddressFamily!=AddressFamily.InterNetwork)return false;
        var b=a.GetAddressBytes();return b[0]==10||b[0]==172&&b[1]>=16&&b[1]<=31||b[0]==192&&b[1]==168;
    }
    // Persist only an explicitly selected Windows network profile. A matching IP alone
    // is not enough because unrelated hotspots often use identical private subnets.
    static readonly string NetworkChoice=Path.Combine(Bridge.Root,"wireless control","lan-profile.txt");
    static string ProfileFor(IPAddress address){
        if(address==null||!LocalIP(address))return null;
        var nic=NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n=>
            n.OperationalStatus==OperationalStatus.Up&&
            (n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211||n.NetworkInterfaceType==NetworkInterfaceType.Ethernet)&&
            n.GetIPProperties().UnicastAddresses.Any(u=>u.Address.Equals(address)));
        if(nic==null)return null;
        int index=nic.GetIPProperties().GetIPv4Properties().Index;
        using(var search=new System.Management.ManagementObjectSearcher(@"root\StandardCimv2",
            "SELECT InstanceID FROM MSFT_NetConnectionProfile WHERE InterfaceIndex="+index)){
            search.Options.Timeout=TimeSpan.FromSeconds(2);
            using(var profiles=search.Get()){
                string key=null;
                foreach(System.Management.ManagementBaseObject profile in profiles){
                    using(profile){
                        Guid id;
                        if(key!=null||!Guid.TryParse(profile["InstanceID"] as string,out id)||id==Guid.Empty)return null;
                        key=nic.Id+" "+id.ToString("N");
                    }
                }
                return key;
            }
        }
    }
    bool SaveNetworkChoice(){
        var remember=Get<CheckBox>("RememberNetwork");
        try{
            if(remember.IsChecked==true&&listener!=null){
                var key=ProfileFor(IPAddress.Parse(listener.Address));
                if(key==null)throw new IOException();
                Directory.CreateDirectory(Path.GetDirectoryName(NetworkChoice));
                File.WriteAllText(NetworkChoice,key);
            }else if(File.Exists(NetworkChoice))File.Delete(NetworkChoice);
            return true;
        }catch(Exception){
            remember.IsChecked=false;
            message="无法保存网络偏好，请检查工具目录权限和 Windows 网络配置。";
            PaintStream();return false;
        }
    }
    bool manualNetwork;
    async void RestoreNetwork(){
        if(!File.Exists(NetworkChoice))return;
        try{
            var choice=File.ReadAllText(NetworkChoice);
            if(string.IsNullOrWhiteSpace(choice))return;
            var box=Get<ComboBox>("DeskNetwork");
            Networks();
            var options=box.Items.Cast<string>().ToArray();
            var match=await Task.Run(()=>options.FirstOrDefault(row=>ProfileFor(IPAddress.Parse(row.Split(' ')[0]))==choice));
            if(manualNetwork||listener!=null||!Window.IsLoaded)return;
            if(match!=null&&box.Items.Contains(match)&&ProfileFor(IPAddress.Parse(match.Split(' ')[0]))==choice){
                box.SelectedItem=match;
                Get<CheckBox>("RememberNetwork").IsChecked=true;
                ToggleStream();
            }else Tell("网络已改变，桌面串流未开启。请确认当前网络后手动开启。");
        }catch(Exception){if(!manualNetwork)Tell("未能确认已保存的网络，请打开「桌面串流」手动连接。",true);}
    }
    void Networks(){
        var box=Get<ComboBox>("DeskNetwork");var old=box.SelectedItem as string;
        var addresses=NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up&&
            (n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211||n.NetworkInterfaceType==NetworkInterfaceType.Ethernet))
            .OrderBy(n=>n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211?0:1)
            .SelectMany(n=>n.GetIPProperties().UnicastAddresses.Where(u=>LocalIP(u.Address)).Select(u=>u.Address+"   ·   "+n.Name)).Distinct().ToList();
        box.ItemsSource=addresses;box.SelectedIndex=addresses.Contains(old)?addresses.IndexOf(old):addresses.Count>0?0:-1;
    }
    // Pairing conveys trust, not an active debug channel. Never merge devices by name.
    void ShowLanPeers(DeskListener.Client[] clients){
        var peers=Get<StackPanel>("LanPeers");
        peers.Children.Clear();
        peers.Visibility=clients.Length==0?Visibility.Collapsed:Visibility.Visible;
        if(clients.Length==0)return;
        peers.Children.Add(new TextBlock{Text="局域网可信设备",Margin=new Thickness(12,4,0,9),FontSize=12,Foreground=Color("#AFC3E2")});
        foreach(var client in clients){
            var label=new TextBlock{Text=client.name,TextTrimming=TextTrimming.CharacterEllipsis,Foreground=Color("#E1EDFF")};
            var row=new Button{Style=(Style)Window.Resources["Side"],HorizontalContentAlignment=HorizontalAlignment.Stretch,
                Content=label,ToolTip=client.name+" · 管理配对与共享"};
            row.Click+=(sender,args)=>{
                Pane(3);
                var list=Get<ComboBox>("TrustedList");
                if(!HasPermission&&list.Items.Contains(client))list.SelectedItem=client;
            };
            peers.Children.Add(row);
        }
    }
    void PaintLanHome(){
        if(File.Exists(Bridge.Adb))return;
        bool active=listener!=null&&!changing;
        Set("Time",changing?"正在开启…":active?"局域网已开启":"局域网未开启");
        Set("EmptyTitle",active?"已开启局域网连接":"让手机或平板找到这台电脑");
        Set("EmptyHelp",active?
            "可信设备 "+clientCount+" 台。打开安卓端「连接我的电脑」，选择此电脑。\n如有新请求，请在「跨端协同」核对配对码。":
            "在可信网络中开启连接，再从安卓端选择这台电脑。\n配对无需 USB 或无线调试。");
        Set("NewWirelessText",active?"管理连接":"连接我的电脑");
    }
    void PaintStream(){
        PaintLanHome();
        var active=listener!=null&&!changing;
        var networks=Get<ComboBox>("DeskNetwork");
        networks.IsEnabled=!changing&&!active;
        Btn("DeskInvite").Content=changing?"请稍候…":active?"停止连接":"开启局域网连接";
        Btn("DeskInvite").IsEnabled=!changing&&(active||networks.SelectedItem!=null);
        Show("ShowCode",active);
        PaintShare();
        Show("ArmDesktop",!HasPermission&&active&&clientCount>0&&requestId==null);
        Show("JumpDisk",accessWifi?.Ready==true);
        Show("DiskAccess",accessWifi?.Ready==true);
        Show("StartClient",accessRoute?.Ready==true);
        Show("Approval",active&&requestId!=null);
        Show("Trusted",active&&clientCount>0);
        Set("AccessHost",active?"局域网已开启    ·    "+listener.Address+":"+listener.Port:"局域网未开启");
        Show("DeskNetwork",!active);
        Show("LocalScreen",!active);
        Btn("DeskInvite").Style=(Style)Window.Resources[active?"Soft":"Primary"];
        Get<CheckBox>("RememberNetwork").IsEnabled=!changing;
        Set("StreamHeader",media?.running==true?"正在共享电脑桌面":HasPermission?"等待安卓端连接":"桌面串流");
        Set("DesktopState",changing?"正在开启":requestId!=null?"确认配对":media?.running==true?"共享中":HasPermission?"等待连接":active?"串流管理":"桌面串流");
        Btn("DesktopEntry").ToolTip=active?"已开启局域网连接，管理配对和本次共享":"局域网连接未开启。点此将电脑桌面串流到手机或平板。";
        Set("DeskStats",active?"可信设备 "+clientCount+" 台    ·    "+(HasPermission?"已允许本次共享":"在安卓端打开「连接我的电脑」"):"选择与手机或平板相同的网络，开启后再允许本次共享。");
        Show("ReceivedRequest",active&&lastMetrics!=null);
        Set("ReceivedRequest",lastMetrics??"");
        Set("AccessText",HasPermission?"管理共享":requestId!=null?"等待配对":active?"协同已开启":"跨端协同");
        Set("LanHelp",message??"仅在可信网络开启。安卓端点「连接我的电脑」，再选择此电脑。");
    }
    void ReadListener(){
        if(changing||listener==null)return;
        try{
            var s=listener.Read();
            if(armed!=s.armed){
                armed=s.armed;
                Btn("ArmDesktop").Content=armed?"取消本次试编授权":"允许下次请求在本机试编一帧";
                message=armed?"30 秒内试编下一次可信请求的主屏画面，仅一帧，不保存、不发送。":null;
            }
            var result=s.metrics?.Describe();
            if(!String.IsNullOrEmpty(s.grant)&&s.grant!=granted)grantExpiry=DateTime.UtcNow.AddSeconds(60);
            granted=s.grant;media=s.media;
            if(media!=null&&s.metrics!=null&&s.metrics.step=="ANNOUNCE"&&s.metrics.frameBytes==0){
                var m=s.metrics;
                result="请求 "+m.width+" × "+m.height+"   ·   "+m.fps+" fps   ·   "+m.kbps+" Kbps"+Environment.NewLine+
                    (m.format==0?"H.264":m.format==1?"HEVC":"AV1")+"   ·   FEC "+m.fec+"%   ·   编码预算 "+m.budget+" Kbps";
            }
            if(result!=lastMetrics&&s.metrics!=null&&s.metrics.step=="ANNOUNCE")message=null;
            lastMetrics=result;
            var id=s.request;
            if(requestId!=id){
                requestId=id;
                Get<TextBox>("HostPin").Clear();
                if(id!=null){
                    if(qrShowing)ReturnToAccess();
                    Set("PendingDevice",(s.name??"安卓设备").Short(45)+"  请求配对");
                    message="只确认本人发起的请求。";
                    if(Open&&Txt("PaneTitle").Text=="跨端协同"){
                        Get<ScrollViewer>("AccessPane").ScrollToTop();
                        Window.Dispatcher.BeginInvoke(new Action(()=>Get<TextBox>("HostPin").Focus()));
                    }
                }
            }
            var key=string.Join(",",s.clients.Select(c=>c.uuid));
            if(clientKey!=key){
                var list=Get<ComboBox>("TrustedList");
                list.ItemsSource=s.clients;ShowLanPeers(s.clients);
                list.SelectedIndex=HasPermission?Array.FindIndex(s.clients,c=>c.uuid==granted):s.clients.Length-1;
                if(clientKey!=null&&s.clients.Length>clientCount)message="配对成功。下次开启连接后，在安卓端选择此电脑即可。";
                clientCount=s.clients.Length;clientKey=key;
            }
            if(message==null)message=s.discoverable?"已发布到局域网。可自动发现、扫码或输入上方地址。":"自动发现不可用。请扫码或在安卓端手动输入上方地址。";
            PaintStream();
        }catch(Exception){StopListener("监听异常，请检查网络后重新开启。");}
    }
    void Decide(bool allow){
        if(listener==null||requestId==null)return;
        var box=Get<TextBox>("HostPin");
        if(allow&&(box.Text.Length!=4||box.Text.Any(c=>c<'0'||c>'9'))){
            message="请输入安卓端显示的四位数字。";PaintStream();box.Focus();return;
        }
        var ok=listener.Decide(requestId,box.Text,allow?1:0);
        box.Clear();
        message=!ok?"请求已失效，请重新连接。":allow?"已提交配对码。请以可信设备列表为准，失败时重新发起配对。":"已拒绝此请求。";
        ReadListener();
    }
    void Revoke(){
        var target=Get<ComboBox>("TrustedList").SelectedItem as DeskListener.Client;
        if(target==null||listener==null)return;
        if(MessageBox.Show(Window,"撤销 "+target.name+" 的授权？下次连接需要重新配对。","可信设备",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        if(listener==null)return;
        message=listener.Decide(target.uuid,"",2)?"已撤销授权。":"撤销失败，请检查设备列表。";
        ReadListener();
    }
    void StopListener(string text){
        streamTimer.Stop();HideInvite();
        listener?.Dispose();listener=null;
        granted=null;media=null;armed=false;changing=false;lastMetrics=clientKey=requestId=null;clientCount=0;message=text;
        Get<TextBox>("HostPin").Clear();Get<ComboBox>("TrustedList").ItemsSource=null;ShowLanPeers(new DeskListener.Client[0]);
        PaintStream();
    }
    async void ToggleStream(){
        if(changing)return;
        manualNetwork=true;
        if(listener!=null){
            if(HasPermission&&MessageBox.Show(Window,"这会结束当前桌面共享和局域网连接。确定停止？","停止连接",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            Get<CheckBox>("RememberNetwork").IsChecked=false;
            bool cleared=SaveNetworkChoice();
            StopListener(cleared?"局域网已关闭。下次可手动开启，已配对的设备会保留。":"局域网已关闭，但未能清除自动连接偏好，请检查目录权限。");return;
        }
        IPAddress address;
        if(!IPAddress.TryParse((Get<ComboBox>("DeskNetwork").SelectedItem as string??"").Split(' ')[0],out address)||!LocalIP(address)){
            message="请选择可用的局域网地址。";PaintStream();return;
        }
        var host=new DeskListener(address.ToString());
        listener=host;changing=true;message="正在加载本机身份…";PaintStream();
        try{
            await Task.Run(()=>host.Start());
            if(listener!=host)return;
            changing=false;message=null;streamTimer.Start();ReadListener();
            if(listener!=host)return;
            if(Get<CheckBox>("RememberNetwork").IsChecked==true)SaveNetworkChoice();
            // The launch button becomes Stop and moves below the selected device. Do not
            // leave keyboard focus on it, or let WPF scroll the new header out of view.
            if(Open&&Txt("PaneTitle").Text=="跨端协同"){
                Btn("ClosePane").Focus();
                _=Window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>
                    Get<ScrollViewer>("AccessPane").ScrollToTop()));
            }
        }catch(Exception ex){
            StopListener(ex is InvalidOperationException?ex.Message:"未能加载内置连接组件，请检查安装文件。");
        }
    }
    void SetupAccess(){
        On("JumpDisk",()=>Get<ScrollViewer>("AccessPane").ScrollToEnd());
        On("Access",()=>Pane(3));
        On("DesktopEntry",()=>Pane(3));
        Get<CheckBox>("RememberNetwork").Click+=(s,e)=>{
            if(listener!=null&&!changing)SaveNetworkChoice();
        };
        On("MapWifi",()=>OpenWifi(true));
        On("BrowseWifi",()=>OpenWifi(false));
        On("StartClient",OpenAndroidDesk);
        On("DeskInvite",ToggleStream);
        Get<ComboBox>("TrustedList").SelectionChanged+=(s,e)=>PaintShare();
        On("ShareDesktop",()=>{
            if(listener==null||changing||armed)return;
            var target=Get<ComboBox>("TrustedList").SelectedItem as DeskListener.Client;
            if(!HasPermission&&target==null)return;
            if(!listener.Share(HasPermission?granted:target.uuid,!HasPermission))message="共享状态已改变，请检查设备授权。";
            ReadListener();
        });
        On("ArmDesktop",()=>{
            if(listener==null||changing||HasPermission||clientCount<1)return;
            listener.EncodeNextFrame(!armed);
            ReadListener();
        });
        On("AllowPair",()=>Decide(true));On("DenyPair",()=>Decide(false));
        On("ShowCode",ShowInvite);On("StopInvite",ReturnToAccess);On("Revoke",Revoke);
        Get<TextBox>("HostPin").KeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Enter){e.Handled=true;Decide(true);}};
        streamTimer.Tick+=(s,e)=>ReadListener();
        Window.Closed+=(s,e)=>{streamTimer.Stop();listener?.Dispose();listener=null;};
    }
    void OpenAndroidDesk(){
        var p=accessRoute;
        Close();
        if(p==null||!p.Same(Route)||p.Epoch?.Alive!=true){Tell("设备已改变，请重新选择",true);return;}
        Run(()=>{
            var result=Bridge.Run(p.Pinned+"shell am start -W --user current -n dev.androiddesk.client.parity/com.limelight.DeskHome",18000);
            if(result.IndexOf("Status: ok",StringComparison.OrdinalIgnoreCase)<0)
                throw new InvalidOperationException("无法启动，请检查是否已安装 Yun Link 安卓端");
            return "已请求打开 "+p.Info.Name+" 上的 "+ProductInfo.Name;
        });
    }
    void PrepareAccess(){
        manualNetwork=true;
        var scroll=Get<ScrollViewer>("AccessPane");
        scroll.MaxHeight=Math.Max(230,Math.Min(520,Window.ActualHeight-142));
        scroll.ScrollToTop();
        accessWifi=current?.Wireless;accessRoute=Route;
        bool wifi=accessWifi?.Ready==true&&accessWifi.Epoch?.Alive==true;
        Set("AccessDevice",wifi?current.Label+"   ·   "+accessWifi.Badge:"请先通过无线调试连接安卓设备");
        Btn("MapWifi").IsEnabled=Btn("BrowseWifi").IsEnabled=wifi;
        Btn("StartClient").IsEnabled=!busy&&accessRoute?.Ready==true;
        var screen=System.Windows.Forms.Screen.PrimaryScreen.Bounds;
        Set("LocalScreen","本机网络    ·    主屏 "+screen.Width+" × "+screen.Height);
        if(listener==null)Networks();
        PaintStream();
    }
    void OpenWifi(bool map){
        var p=accessWifi;
        Close();
        if(p==null||!p.Same(current?.Wireless)||p.Epoch?.Alive!=true){
            Tell("无线连接已改变，请重新选择设备",true);return;
        }
        if(!p.Same(Route)){
            if(browsers.Any(v=>v.Active&&(v.Running||v.Mounted))){
                Tell("请先结束当前传输并卸载磁盘，再选择无线通道",true);return;
            }
            preferUSB=false;
            Draw();
        }
        if(!p.Same(Route)){Tell("无线设备已断开",true);return;}
        BrowseFiles(false);
        var view=browsers.FirstOrDefault(v=>!fixedViews.Contains(v)&&v.Active&&v.Bound.Same(p));
        if(map&&view!=null)view.MountPath(AdbFileEndpoint.Storage);
    }
}
}
