using System;
using System.Threading;
using System.Threading.Tasks;

namespace DroidDesk {
// Shared by the desktop, device-tool integration and diagnostic builds.
// Existing app data, pairing IDs and protocol names must survive a rebrand.
internal static class ProductInfo {
    internal const string Name="Yun Link";
    internal const string Description="让 Windows、Android、iPhone 和 iPad 协同工作。用电脑键鼠操控手机，在独立窗口运行安卓桌面，或把平板接上大屏，用触控板和虚拟手柄操作应用。支持文件互传、虚拟磁盘、剪贴板共享和电脑串流。";
    internal const string NumericVersion="1.4.0";
    internal const string Version=NumericVersion;
    internal const string UserAgent="Yun-Link/"+Version;
    internal const string Repository="YunxinZeng/Yun-Link";
    internal const string Releases="https://github.com/"+Repository+"/releases/latest";
    internal const string ReleaseApi="https://api.github.com/repos/"+Repository+"/releases/latest";
}

// Future providers have separate trust boundaries. These interfaces do not start services.
internal interface IAndroidFolderSession : IDisposable {
    string PeerId {get;}
    string GrantId {get;}
    CancellationToken Revoked {get;}
    FileEndpoint Folder {get;}
}
internal enum SharePermission { ReadOnly, Inbox, ReadWrite }
internal interface ILanShareHost : IDisposable {
    Task StartAsync(string interfaceId,CancellationToken stop);
    Task<string> GrantAsync(string pairedPeerId,string directory,SharePermission access,CancellationToken stop);
    Task RevokeAsync(string grantId,CancellationToken stop);
}
internal interface IGameStreamProvider {
    Task<bool> IsAvailableAsync(CancellationToken stop);
    Task<IDisposable> StartAsync(string pairedHostId,string applicationId,int width,int height,int fps,CancellationToken stop);
}
internal interface IControllerMonitor : IDisposable {
    event Action<string,int,double> AxisChanged;
    event Action<string,int,bool> ButtonChanged;
    event Action<string> Disconnected;
}
}
