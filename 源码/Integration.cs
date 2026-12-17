using System;
using System.Threading;
using System.Threading.Tasks;

namespace DroidDesk {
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
