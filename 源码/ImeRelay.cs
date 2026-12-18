using System;
using System.Diagnostics;
using System.IO;

namespace DroidDesk {
// Text stays inside the selected scrcpy session. No keyboard hook, key simulations,
// foreground-window changes, Windows clipboard writes or text logs.
internal static class ImeRelay {
    internal static string Server=>Path.Combine(Bridge.Screen,"linkdesk-server");
    internal static string Player=>Path.Combine(Bridge.Screen,"LinkDesk.Mirror.exe");
    internal static bool NeuralReady=>File.Exists(Player)
        &&File.Exists(Path.Combine(Bridge.Screen,"LinkDesk.NR.dll"))
        &&File.Exists(Path.Combine(Bridge.Screen,@"NR\nvngx.dll_dlssnr.dll"))
        &&File.Exists(Path.Combine(Bridge.Screen,@"NR\nvngx_dlssnr.dll"));
    internal static void Configure(ProcessStartInfo psi,bool text,bool neural,string frameFile=null){
        // A fresh session must not inherit a different device's profile.
        psi.EnvironmentVariables.Remove("LINKDESK_FRAME_SETTINGS");
        psi.EnvironmentVariables.Remove("LINKDESK_NR");
        if(!string.IsNullOrEmpty(frameFile)&&File.Exists(Player)){
            psi.FileName=Player;
            psi.WorkingDirectory=Bridge.Screen;
            psi.EnvironmentVariables["LINKDESK_FRAME_SETTINGS"]=frameFile;
        }
        if(text){
            if(!File.Exists(Server))throw new IOException("缺少 LinkDesk 输入组件，请补齐投屏文件或在投屏设置选择兼容按键模式。");
            psi.EnvironmentVariables["SCRCPY_SERVER_PATH"]=Server;
        }
        if(neural){
            if(!NeuralReady)throw new IOException("缺少 DLSS-NR 模型或组件，请在投屏设置关闭增强。");
            psi.FileName=Player;
            psi.WorkingDirectory=Bridge.Screen;
            psi.Arguments+=" --hwdec=disabled --render-driver=direct3d11";
            psi.EnvironmentVariables["LINKDESK_NR"]="1";
        }
    }
}
}
