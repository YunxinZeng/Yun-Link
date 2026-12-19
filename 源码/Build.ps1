param([switch]$LinkCheck,[switch]$Check,[switch]$Preview,[string]$OutputDir,[switch]$LocalTest,[switch]$HostCheck,[string]$VPlus,
      [string]$DeviceToolsRoot=$env:ANDROIDDESK_DEVICE_TOOLS,[switch]$LanOnly)
$ErrorActionPreference="Stop"
$panelBuild=!($Check -or $LinkCheck -or $Preview -or $LocalTest -or $HostCheck)
if($panelBuild -and !$LanOnly -and $DeviceToolsRoot){
    $DeviceToolsRoot=(Get-Item -LiteralPath $DeviceToolsRoot -ErrorAction Stop).FullName
}
Push-Location -LiteralPath $PSScriptRoot
try{
$root=Split-Path -Parent $PSScriptRoot
$out=$root
$options=@('/deterministic+','/platform:x64')
if($LocalTest){$options+='/define:LOCAL_TEST'}
if($OutputDir){$out=[IO.Directory]::CreateDirectory($OutputDir).FullName}
if($panelBuild -and !$LanOnly){
    if(!$DeviceToolsRoot -and (Test-Path -LiteralPath "$out\adb\adb.exe")){$DeviceToolsRoot=$out}
    if(!$DeviceToolsRoot){throw 'Desktop builds require -DeviceToolsRoot <local AndroidDesk tools folder>. For LAN-only tests use a separate output folder and -LanOnly.'}
    & "$PSScriptRoot\StageDeviceTools.ps1" -DeviceToolsRoot $DeviceToolsRoot -OutputDir $out
}
$core=@('ImeRelay.cs','Bridge.cs','WirelessDesktop.cs','DockWindow.cs','AdbDiscovery.cs','AdbWire.cs','AdbFileEndpoint.cs','FileEndpoint.cs','TransferQueue.cs','NativeDrive.cs','DriveChanges.cs','Integration.cs')
if($Check){$core+=@('StreamQuality.cs','TouchChannel.cs')}
$ui=@('Desk.cs','FileManagerWindow.cs','FilePane.cs')
$ui+=@('DeskAccess.cs','DeskListener.cs','Companions.cs','ClipboardLink.cs','AppleDesk.cs','AppleInput.cs','AppleFrame.cs','AppleVideo.cs','AppleHub.cs','AppleFiles.cs','AndroidFrame.cs','Components.cs','AppleDrivers.cs')
$options+='/r:System.Web.Extensions.dll'
$ui+='/r:System.IO.Compression.dll'
$refsNetwork='/r:System.Management.dll'
if($LocalTest){throw 'Legacy CoreLab is archived. Use the standard WPF entry.'}
if($HostCheck){
 if(!$OutputDir -or !$VPlus -or $Check -or $LocalTest -or $Preview){throw 'HostCheck requires isolated OutputDir and VPlus, without other modes'}
 $options+=@('/define:HOST_CHECK')
 $ui+='HostCore.cs'
 & "$root\tools\host\MakeAnnounce.ps1" -VPlus $VPlus -OutputDir $out
 & "$PSScriptRoot\Native\BuildHost.ps1" -OutputDir $out
} elseif(!$Check -and !$LinkCheck){ & "$PSScriptRoot\Native\BuildListener.ps1" -OutputDir $out }
$csc=Get-ChildItem -Path "${env:ProgramFiles(x86)}\Microsoft Visual Studio\*\*\MSBuild\Current\Bin\Roslyn\csc.exe","$env:ProgramFiles\Microsoft Visual Studio\*\*\MSBuild\Current\Bin\Roslyn\csc.exe" -ErrorAction SilentlyContinue |Sort-Object LastWriteTime -Descending | Select-Object -First 1 -ExpandProperty FullName
if(!$csc){throw 'Visual Studio Roslyn compiler required'}
$fx="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$q="$root\wireless control\QRCoder.dll"
$refs=@("/r:$fx\WPF\WindowsFormsIntegration.dll","/r:$fx\WPF\WindowsBase.dll","/r:$fx\WPF\PresentationCore.dll","/r:$fx\WPF\PresentationFramework.dll","/r:$fx\WPF\System.Xaml.dll","/r:System.Drawing.dll","/r:$q","/resource:$q,QRCoder.dll","/resource:Panel.xaml,Panel.xaml","/resource:Files.xaml,Files.xaml","/resource:FilePane.xaml,FilePane.xaml","/r:System.Windows.Forms.dll")
if(!(Test-Path "$fx\WPF\System.Xaml.dll")){$refs=$refs -replace 'WPF\\System.Xaml.dll','System.Xaml.dll'}
if($Check){
 & $csc /nologo /target:exe /utf8output /codepage:65001 "/out:$out\Check.exe" Check.cs DockWindowCheck.cs FoundationInfo.cs DeviceCheck.cs DriveCheck.cs FileChecks.cs TouchChecks.cs @core
 if($LASTEXITCODE){throw 'Check build failed'}
 & "$out\Check.exe"
 if($LASTEXITCODE){throw 'Check failed'}
} elseif($LinkCheck){
 & $csc /nologo /target:exe /r:System.Web.Extensions.dll /utf8output /codepage:65001 "/out:$out\LinkCheck.exe" $refsNetwork /define:LINK_CHECK /main:DroidDesk.LinkCheck /win32manifest:app.manifest @refs @ui @core LinkCheck.cs LinkDeviceCheck.cs AndroidFrameCheck.cs
 if($LASTEXITCODE){throw 'LinkCheck build failed'}
} elseif($Preview){
 & $csc /nologo /target:exe /r:System.Web.Extensions.dll /utf8output /codepage:65001 "/out:$out\Preview.exe" $refsNetwork /main:DroidDesk.Preview /win32manifest:app.manifest @refs @ui @core Preview.cs FilePreview.cs
 if($LASTEXITCODE){throw 'Preview build failed'}
} else {
 $panel=if($HostCheck){'AndroidDesk.HostCheck.exe'}else{'Yun Link.exe'}
 & $csc /nologo /target:winexe @options $refsNetwork /optimize+ /utf8output /codepage:65001 "/out:$out\$panel" /win32icon:Desk.ico /win32manifest:app.manifest @refs @ui @core
 if($LASTEXITCODE){throw 'Build failed'}
 if($HostCheck){
    $process=Start-Process -FilePath "$out\$panel" -ArgumentList '--verify-host' -PassThru -Wait -WindowStyle Hidden
    if(Test-Path "$out\host-check.log"){Get-Content "$out\host-check.log" -Encoding UTF8}
    if($process.ExitCode -ne 0){throw "Host check failed $($process.ExitCode)"}
 }
}
}finally{Pop-Location}
