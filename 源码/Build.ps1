param([switch]$LinkCheck,[switch]$Check,[switch]$Preview,[string]$OutputDir,[switch]$LocalTest,[switch]$HostCheck,[string]$VPlus,
      [string]$DeviceToolsRoot=$env:ANDROIDDESK_DEVICE_TOOLS,[switch]$LanOnly,[string]$DockApk,[string]$DockRuntimeZip)
$ErrorActionPreference="Stop"
if($DockApk){$DockApk=(Get-Item -LiteralPath $DockApk -ErrorAction Stop).FullName}
if($DockRuntimeZip){
    if(!$OutputDir -or $LanOnly){throw 'A complete dock runtime needs an isolated desktop -OutputDir.'}
    $DockRuntimeZip=(Get-Item -LiteralPath $DockRuntimeZip).FullName
}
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
# BuildLinkDesk may already have produced its own patched scrcpy server. A
# local WPF-only build must also carry this exact input/virtual-display binary.
if(($panelBuild -or $Check -or $LinkCheck) -and !$LanOnly -and $DeviceToolsRoot){
    $server=Join-Path $DeviceToolsRoot 'Screen control miracast\linkdesk-server'
    $inputDir=Join-Path $out 'Screen control miracast'
    $targetServer=Join-Path $inputDir 'linkdesk-server'
    if((Test-Path -LiteralPath $server -PathType Leaf) -and !(Test-Path -LiteralPath $targetServer)){
        [void][IO.Directory]::CreateDirectory($inputDir)
        [IO.File]::Copy($server,$targetServer,$false)
        if((Get-FileHash -LiteralPath $server).Hash -ne (Get-FileHash -LiteralPath $targetServer).Hash){
            throw 'Input server copy failed'
        }
    }
}
$core=@('ImeRelay.cs','Bridge.cs','WirelessDesktop.cs','DockWindow.cs','DockControl.cs','AdbDiscovery.cs','AdbWire.cs','AdbFileEndpoint.cs','FileEndpoint.cs','TransferQueue.cs','NativeDrive.cs','DriveChanges.cs','Integration.cs')
# app_process must never load untrusted APK code under the shell UID. Embed
# a verified digest into every build variant, never read a mutable sidecar at runtime.
$pinFile="$PSScriptRoot\DockPreview.sha256"
if($DockApk){
    if(!$OutputDir -or $out -eq $root){throw 'Use an isolated -OutputDir when binding a signed APK.'}
    $signer="$env:ANDROID_HOME\build-tools\36.0.0\lib\apksigner.jar"
    $java=if($env:JAVA_HOME){"$env:JAVA_HOME\bin\java.exe"}else{'java.exe'}
    $hash=(Get-FileHash -LiteralPath $DockApk -Algorithm SHA256).Hash
    $signing=& $java -jar $signer verify --verbose --print-certs $DockApk
    if($LASTEXITCODE -or $signing -notcontains 'Verified using v2 scheme (APK Signature Scheme v2): true' -or
       $signing -notcontains 'Number of signers: 1' -or
       $signing -notcontains 'Signer #1 certificate SHA-256 digest: dfea6a4a841990dd325be097003476369ec37ec40706d8fe60aa8baacccb689c'){
        throw 'Dock APK signature or signer changed.'
    }
    # aapt on Windows misreads a non-ASCII absolute path. Pass only the file name.
    Push-Location -LiteralPath ([IO.Path]::GetDirectoryName($DockApk))
    try{
        $identity=& "$env:ANDROID_HOME\build-tools\36.0.0\aapt.exe" dump badging ('.\'+[IO.Path]::GetFileName($DockApk))
        if($LASTEXITCODE -or !($identity -match "^package: name='dev\.androiddesk\.client\.parity' versionCode='121531057' versionName='1\.4\.0'") -or
           !($identity -match "^launchable-activity: name='com\.limelight\.DeskHome'") -or
           $hash -ne (Get-FileHash -LiteralPath $DockApk -Algorithm SHA256).Hash){
            throw 'Only the matching Yun Link 1.4.0 APK can be bound to this desktop.'
        }
    }finally{Pop-Location}
    $pinFile="$out\verified-dock.sha256"
    [IO.File]::WriteAllText($pinFile,$hash,[Text.Encoding]::ASCII)
}
if(Test-Path -LiteralPath $pinFile){
    if((Get-Content -LiteralPath $pinFile -Raw).Trim() -notmatch '\A[0-9A-Fa-f]{64}\z'){throw 'Invalid dock APK digest'}
    $core+="/resource:$pinFile,YunLink.Dock.SHA256"
}
if($DockRuntimeZip){
    py -3 -B -X utf8 "$root\tools\stage_dock_runtime.py" $DockRuntimeZip $out
    if($LASTEXITCODE){throw 'Complete dock runtime staging failed.'}
}
if($panelBuild -and !$LanOnly -and ($DockApk -or $DockRuntimeZip)){
    # Both a source build via BuildLinkDesk and an offline runtime build must
    # supply the native components before producing a paired desktop.
    foreach($required in 'Apple\iPhoneMirror.Core.dll','Apple\iPhoneMirror.Driver.exe',
        'Apple\Wireless\iPhoneMirror.WirelessHost.exe','Apple\Wireless\iPhoneMirror.AirPlayControl.dll',
        'Apple\tools\iUsbBridge.exe','Apple\Frames\apple-device-frames.json',
        'Screen control miracast\LinkDesk.Mirror.exe','Screen control miracast\LinkDesk.NR.dll',
        'Screen control miracast\NR\nvngx.dll_dlssnr.dll','Screen control miracast\linkdesk-server'){
        if(!(Test-Path -LiteralPath (Join-Path $out $required) -PathType Leaf)){
            throw "Incomplete paired desktop: missing $required. Pass -DockRuntimeZip or build with BuildLinkDesk.ps1 -AppleRoot ... -OptiRoot ..."
        }
    }
}
if($Check){$core+=@('StreamQuality.cs','TouchChannel.cs')}
$ui=@('Desk.cs','DesktopSettings.cs','FileManagerWindow.cs','FilePane.cs')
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
 & $csc /nologo /target:exe /win32manifest:app.manifest /utf8output /codepage:65001 "/out:$out\Check.exe" Check.cs DockWindowCheck.cs FoundationInfo.cs DeviceCheck.cs DriveCheck.cs FileChecks.cs TouchChecks.cs @core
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
