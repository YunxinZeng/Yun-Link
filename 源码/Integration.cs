using System;
using System.Threading;
using System.Threading.Tasks;

namespace DroidDesk {
// Shared by the desktop, device-tool integration and diagnostic builds.
// Existing app data, pairing IDs and protocol names must survive a rebrand.
internal static class ProductInfo {
    internal const string Name="Yun Link";
    internal const string Description="在 Windows 上连接 Android、iPhone 和 iPad，轻松投屏、用键鼠操控设备、传文件和共享剪贴板。";
    internal const string NumericVersion="1.3.2";
    internal const string Version=NumericVersion+"-dock.3";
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
