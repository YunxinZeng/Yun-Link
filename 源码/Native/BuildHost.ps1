param([Parameter(Mandatory=$true)][string]$OutputDir,
      [string]$BoostInclude=$env:ANDROIDDESK_BOOST_INCLUDE,
      [string]$CryptoInclude=$env:ANDROIDDESK_OPENSSL_INCLUDE,
      [string]$CryptoLib=$env:ANDROIDDESK_CRYPTO_LIB)
$ErrorActionPreference='Stop'
$vs=Get-ChildItem -Path ("${env:ProgramFiles(x86)}\Microsoft Visual Studio\*\*\VC\Auxiliary\Build\vcvars64.bat"),"$env:ProgramFiles\Microsoft Visual Studio\*\*\VC\Auxiliary\Build\vcvars64.bat" -ErrorAction SilentlyContinue | Select-Object -First 1
if(!$vs){throw 'MSVC x64 required'}
if(!$BoostInclude -or !(Test-Path "$BoostInclude\boost\math\distributions\binomial.hpp")){throw 'Set ANDROIDDESK_BOOST_INCLUDE'}
if(!$CryptoInclude -or !(Test-Path "$CryptoInclude\openssl\evp.h")){throw 'Set ANDROIDDESK_OPENSSL_INCLUDE'}
if(!$CryptoLib -or !(Test-Path -LiteralPath $CryptoLib)){throw 'Set ANDROIDDESK_CRYPTO_LIB'}
$out=[IO.Directory]::CreateDirectory($OutputDir).FullName
$build=[IO.Directory]::CreateDirectory((Join-Path $out 'host-obj')).FullName
$root=Join-Path $PSScriptRoot 'Host'
$manifest=Get-Content -LiteralPath "$root\sources.json" -Raw | ConvertFrom-Json
foreach($item in $manifest.PSObject.Properties){
    if((Get-FileHash -LiteralPath "$root\$($item.Name)").Hash -ne $item.Value.local){throw "Unexpected host input $($item.Name)"}
}
$units=@('src\crypto.cpp','src\client_family.cpp','src\launch_session_manager.cpp','src\clipboard_bridge.cpp','src\streaming\fec.cpp','src\streaming\bitrate.cpp',
         'src\platform\windows\display_base.cpp','src\platform\windows\display_vram.cpp','src\rtsp.cpp','src\nvhttp\pairing.cpp')
$media=Join-Path $PSScriptRoot 'Foundation'
$nvenc=@('nvenc\frame_budget.cpp','hdr\dynamic_hdr_selection.cpp','video_hdr_metadata.cpp','nvenc\win\nvenc_dynamic_factory.cpp')
$nvenc+=1100,1200,1300,1301 | ForEach-Object {"nvenc\win\impl\nvenc_dynamic_factory_$_.cpp"}
[void][IO.Directory]::CreateDirectory("$build\deps")
$opts=@('/nologo /sourceDependencies deps/ /MP6 /LD /O2 /MD /utf-8 /EHsc /std:c++20 /bigobj /DNOMINMAX /DWIN32_LEAN_AND_MEAN /D_CRT_SECURE_NO_WARNINGS /D_DISABLE_CONSTEXPR_MUTEX_CONSTRUCTOR /DBOOST_ALL_NO_LIB /Fe:AndroidDesk.Host.dll',
    "/I""$root"" /I""$media"" /I""$media\sdk"" /I""$media\av"" /I""$BoostInclude"" /I""$CryptoInclude""")
$opts+=$units | ForEach-Object {"""$root\$_"""}
$opts+=$nvenc | ForEach-Object {"""$media\src\$_"""}
$opts+="""$PSScriptRoot\HostApi.cpp"""
$opts+="RtspParser.obj /link /Brepro /MAP:AndroidDesk.Host.map ""$CryptoLib"" crypt32.lib advapi32.lib ws2_32.lib user32.lib gdi32.lib bcrypt.lib dxguid.lib d3d11.lib dxgi.lib"
[IO.File]::WriteAllLines("$build\host.rsp",$opts,[Text.Encoding]::Unicode)
$previous=$env:ANDROIDDESK_VCVARS
Push-Location -LiteralPath $build
try{
    $env:ANDROIDDESK_VCVARS=$vs.FullName
    [IO.File]::WriteAllLines("$build\common.rsp",@('/nologo /sourceDependencies deps/ /c /O2 /MD /utf-8 /std:c11 /DNOMINMAX /D_CRT_SECURE_NO_WARNINGS',"""$root\moonlight-common-c\src\RtspParser.c"""),[Text.Encoding]::Unicode)
    & $env:ComSpec /d /s /c 'call "%ANDROIDDESK_VCVARS%" >nul && cl.exe @common.rsp && cl.exe @host.rsp'
    if($LASTEXITCODE){throw 'Host module build failed'}
    Copy-Item -LiteralPath "$build\AndroidDesk.Host.dll" -Destination $out -Force
    $licenses=[IO.Directory]::CreateDirectory("$out\licenses\host").FullName
    Copy-Item -Path "$root\licenses\*.txt" -Destination $licenses
    Copy-Item -LiteralPath "$media\sources.json" -Destination "$licenses\nvenc-sources.json"
    Copy-Item -LiteralPath "$root\LICENSE","$root\NOTICE","$root\sources.json" -Destination $licenses
    Copy-Item -LiteralPath "$root\moonlight-common-c\LICENSE.txt" -Destination "$licenses\moonlight-common-c.txt"
}finally{
    $env:ANDROIDDESK_VCVARS=$previous
    Pop-Location
}
