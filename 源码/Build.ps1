param([switch]$Check,[switch]$Preview)
$ErrorActionPreference="Stop"
Push-Location -LiteralPath $PSScriptRoot
try{
$root=Split-Path -Parent $PSScriptRoot
$csc=Get-ChildItem -Path "${env:ProgramFiles(x86)}\Microsoft Visual Studio\*\*\MSBuild\Current\Bin\Roslyn\csc.exe","$env:ProgramFiles\Microsoft Visual Studio\*\*\MSBuild\Current\Bin\Roslyn\csc.exe" -ErrorAction SilentlyContinue |Sort-Object LastWriteTime -Descending | Select-Object -First 1 -ExpandProperty FullName
if(!$csc){throw 'Visual Studio Roslyn compiler required'}
$fx="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$q="$root\wireless control\QRCoder.dll"
$refs=@("/r:$fx\WPF\WindowsBase.dll","/r:$fx\WPF\PresentationCore.dll","/r:$fx\WPF\PresentationFramework.dll","/r:$fx\WPF\System.Xaml.dll","/r:System.Drawing.dll","/r:$q","/resource:$q,QRCoder.dll","/resource:Panel.xaml,Panel.xaml")
if(!(Test-Path "$fx\WPF\System.Xaml.dll")){$refs=$refs -replace 'WPF\\System.Xaml.dll','System.Xaml.dll'}
if($Check){
 & $csc /nologo /target:exe /utf8output /codepage:65001 "/out:$root\Check.exe" Check.cs Bridge.cs
 if($LASTEXITCODE){throw 'Check build failed'}
 & "$root\Check.exe"
 if($LASTEXITCODE){throw 'Check failed'}
} elseif($Preview){
 & $csc /nologo /target:exe /utf8output /codepage:65001 "/out:$root\Preview.exe" /main:DroidDesk.Preview /win32manifest:app.manifest @refs Desk.cs Bridge.cs Preview.cs
 if($LASTEXITCODE){throw 'Preview build failed'}
} else {
 & $csc /nologo /target:winexe /optimize+ /utf8output /codepage:65001 "/out:$root\安卓设备管理面板.exe" /win32icon:Desk.ico /win32manifest:app.manifest @refs Desk.cs Bridge.cs
 if($LASTEXITCODE){throw 'Build failed'}
}
}finally{Pop-Location}
