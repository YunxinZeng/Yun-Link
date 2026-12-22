# Run from PowerShell 7 after tools/get_link_inputs.py. Pass an isolated short ASCII
# work path (e.g. an unused subst mapping). Never stage from a configured user's folder wholesale.
param([Parameter(Mandatory)][string]$Work,[Parameter(Mandatory)][string]$OutputDir,
      [Parameter(Mandatory)][string]$DeviceToolsRoot,[string]$AppleRoot,[switch]$PhoneFrames,[string]$OptiRoot,[string]$Model,[switch]$PublicPackage,[string]$DockApk)
$ErrorActionPreference='Stop'
$repo=Split-Path -Parent $PSScriptRoot
$work=(Get-Item -LiteralPath $Work).FullName
if($work -match '[^\x21-\x7E]'){throw 'Use a short ASCII working path for aidl and clang.'}
if($env:LINKDESK_TEST_SDL -or $env:LINKDESK_TEST_FRAME){throw 'The SDL test build must be separate from the application.'}
$out=[IO.Directory]::CreateDirectory($OutputDir).FullName
if($PublicPackage -and ((Get-ChildItem -Force -LiteralPath $out) -or !$AppleRoot -or !$OptiRoot)){throw 'Use an empty staging directory with AppleRoot and OptiRoot.'}
$screen=Join-Path $out 'Screen control miracast'
if(Test-Path "$screen\winmm.dll"){throw "Select a clean output directory."}
& "$PSScriptRoot\StageDeviceTools.ps1" -DeviceToolsRoot $DeviceToolsRoot -OutputDir $out
py -3 -X utf8 -B "$repo\tools\build_mirror.py" $work $screen
if($LASTEXITCODE){throw 'scrcpy server build failed'}
if($OptiRoot){
    & "$PSScriptRoot\Mirror\BuildNr.ps1" -OutputDir $screen
}
if($OptiRoot -or $AppleRoot -or $PhoneFrames){
    py -3 -X utf8 -B "$repo\tools\build_mirror.py" $work $screen --client
    if($LASTEXITCODE){throw 'scrcpy client build failed'}
}
$source=if($AppleRoot -or $PhoneFrames){"$work\iphone-source"}else{$null}
& "$PSScriptRoot\StageLink.ps1" -OutputDir $out -AppleRoot $AppleRoot -AppleSource $source -OptiRoot $OptiRoot -Model $Model -PublicPackage:$PublicPackage
if($PublicPackage){
    & "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /nowarn:0649 /r:System.Drawing.dll /r:System.Web.Extensions.dll "/out:$work\DrawFrames.exe" "$repo\tools\DrawFrames.cs"
    if($LASTEXITCODE){throw 'Drawing tool failed to compile'}
    & "$work\DrawFrames.exe" "$out\Apple\Frames" "$PSScriptRoot\AppleFrame.cs"
    if($LASTEXITCODE){throw 'Frame generation failed'}
}
& "$PSScriptRoot\Build.ps1" -DeviceToolsRoot $DeviceToolsRoot -OutputDir $out -DockApk $DockApk
Copy-Item -LiteralPath "$repo\THIRD-PARTY-NOTICES.txt","$repo\LICENSE","$repo\wireless control\QRCoder-LICENSE.txt" -Destination "$out\licenses"
Get-FileHash -LiteralPath "$out\Yun Link.exe","$out\AndroidDesk.Host.dll","$screen\linkdesk-server"
