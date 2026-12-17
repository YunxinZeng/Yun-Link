param([Parameter(Mandatory=$true)][string]$VPlus,[Parameter(Mandatory=$true)][string]$OutputDir)
$ErrorActionPreference='Stop'
$vs=Get-ChildItem -Path ("${env:ProgramFiles(x86)}\Microsoft Visual Studio\*\*\VC\Auxiliary\Build\vcvars64.bat"),"$env:ProgramFiles\Microsoft Visual Studio\*\*\VC\Auxiliary\Build\vcvars64.bat" -ErrorAction SilentlyContinue | Select-Object -First 1
if(!$vs){throw 'MSVC x64 required'}
$core=Join-Path $VPlus 'app\src\main\jni\moonlight-core\moonlight-common-c'
$out=[IO.Directory]::CreateDirectory($OutputDir).FullName
$build=[IO.Directory]::CreateDirectory("$out\vplus-obj").FullName
py -3 -X utf8 "$PSScriptRoot\extract.py" $VPlus $build
if($LASTEXITCODE){throw 'V+ source validation failed'}
$opts=@('/nologo /Gy /Gw /O2 /MD /std:c11 /experimental:c11atomics /utf-8 /DNDEBUG /D_CRT_SECURE_NO_WARNINGS /Fe:fixture.exe',"/I""$core\src"" /I""$core\enet\include""",'Context.c',"""$PSScriptRoot\MakeAnnounce.c""")
$opts+=@('SdpGenerator','RtspParser','PyrowaveProtocol') | ForEach-Object {"""$core\src\$_.c"""}
$opts+='/link /OPT:REF ws2_32.lib'
[IO.File]::WriteAllLines("$build\fixture.rsp",$opts,[Text.Encoding]::Unicode)
$previous=$env:ANDROIDDESK_VCVARS
Push-Location -LiteralPath $build
try {
    $env:ANDROIDDESK_VCVARS=$vs.FullName
    & $env:ComSpec /d /s /c 'call "%ANDROIDDESK_VCVARS%" >nul && cl.exe @fixture.rsp'
    if($LASTEXITCODE){throw 'V+ fixture build failed'}
    foreach($codec in @('h264','hevc','av1')){
    & .\fixture.exe "$out\vplus-$codec.rtsp" $codec
    if($LASTEXITCODE){throw "V+ fixture failed $LASTEXITCODE"}
    }
}finally{
    $env:ANDROIDDESK_VCVARS=$previous
    Pop-Location
}
