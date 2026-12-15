[Setup]
AppId=YunxinZeng.AndroidDesk
AppName=AndroidDesk
AppVersion=1.0.0
AppPublisher=YunxinZeng
AppUpdatesURL=https://github.com/YunxinZeng/AndroidDesk/releases/latest
DefaultDirName={localappdata}\Programs\AndroidDesk
DefaultGroupName=AndroidDesk
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
OutputDir=..
OutputBaseFilename=AndroidDesk-Setup-x64-v1.0.0
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
[Files]
Source: "..\AndroidDesk-Windows\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "Get-PlatformTools.ps1"; DestDir: "{app}"; Flags: ignoreversion
[Icons]
Name: "{group}\AndroidDesk"; Filename: "{app}\安卓设备管理面板.exe"
[Tasks]
Name: googleadb; Description: "Download Android Platform-Tools from Google (SDK terms: developer.android.com/tools/releases/platform-tools)"; Flags: unchecked
[Run]
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\Get-PlatformTools.ps1"" -InstallDir ""{app}"""; Tasks: googleadb; StatusMsg: "Downloading Android Platform-Tools..."
