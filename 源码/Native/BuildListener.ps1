param([Parameter(Mandatory=$true)][string]$OutputDir)
$ErrorActionPreference='Stop'
$vs=Get-ChildItem -Path ("${env:ProgramFiles(x86)}\Microsoft Visual Studio\*\*\VC\Auxiliary\Build\vcvars64.bat"),"$env:ProgramFiles\Microsoft Visual Studio\*\*\VC\Auxiliary\Build\vcvars64.bat" -ErrorAction SilentlyContinue | Select-Object -First 1
$root="$PSScriptRoot\Listener"
$out=[IO.Directory]::CreateDirectory($OutputDir).FullName
$obj=[IO.Directory]::CreateDirectory("$out\listener-obj").FullName
[void][IO.Directory]::CreateDirectory("$obj\deps")
$ssl=$env:ANDROIDDESK_OPENSSL3
if(!$vs -or !(Test-Path "$env:ANDROIDDESK_BOOST_INCLUDE\boost\beast.hpp") -or !(Test-Path "$ssl\lib\libssl.lib")){throw 'Set ANDROIDDESK_OPENSSL3, ANDROIDDESK_BOOST_INCLUDE and install MSVC'}
$inputs=Get-Content "$root\sources.json" -Raw | ConvertFrom-Json
$files=@()
foreach($item in $inputs.PSObject.Properties){
    $path="$root\$($item.Name)"
    if((Get-FileHash $path).Hash -ne $item.Value.local){throw "Changed source $path"}
    if($path.EndsWith('.cpp')){$files+=$path}
}
$files+="$PSScriptRoot\ListenerApi.cpp"
$hostRoot="$PSScriptRoot\Host"
$common=Get-Content "$hostRoot\sources.json" -Raw|ConvertFrom-Json
foreach($item in $common.PSObject.Properties){
    if((Get-FileHash "$hostRoot\$($item.Name)").Hash -ne $item.Value.local){throw "Unexpected Host input $($item.Name)"}
}
$files+=@("$hostRoot\src\streaming\bitrate.cpp","$hostRoot\src\streaming\fec.cpp")
$media=Join-Path $PSScriptRoot 'Foundation'
$files+=@("$PSScriptRoot\Encoder.cpp","$hostRoot\src\platform\windows\display_base.cpp","$hostRoot\src\platform\windows\display_vram.cpp")
$nvenc=@('nvenc\frame_budget.cpp','hdr\dynamic_hdr_selection.cpp','video_hdr_metadata.cpp','nvenc\win\nvenc_dynamic_factory.cpp')
$nvenc+=1100,1200,1300,1301 | ForEach-Object {"nvenc\win\impl\nvenc_dynamic_factory_$_.cpp"}
$files+=$nvenc | ForEach-Object {"$media\src\$_"}
$opus=$env:ANDROIDDESK_OPUS
if(!(Test-Path "$opus\include\opus_multistream.h")){throw 'ANDROIDDESK_OPUS required'}
$enet=@('callbacks','compress','host','list','packet','peer','protocol','win32')
$optsC=@('/nologo /c /sourceDependencies deps/ /O2 /MD /utf-8 /std:c11 /DNOMINMAX',"""$hostRoot\moonlight-common-c\src\RtspParser.c""")
$optsC+="/DENET_BUILDING_LIB /I""$root\enet\include"""
$optsC+=$enet | ForEach-Object {"""$root\enet\$_.c"""}
[IO.File]::WriteAllLines("$obj\parser.rsp",$optsC,[Text.Encoding]::Unicode)
$opts=@('/nologo /sourceDependencies deps/ /MP6 /c /O2 /MD /utf-8 /EHsc /std:c++20 /bigobj /DNOMINMAX /DWIN32_LEAN_AND_MEAN /D_CRT_SECURE_NO_WARNINGS /D_DISABLE_CONSTEXPR_MUTEX_CONSTRUCTOR /DBOOST_ALL_NO_LIB /D_WIN32_WINNT=0x0a00 /DBOOST_BIND_GLOBAL_PLACEHOLDERS',
"/I""$root\enet\include"" /I""$opus\include"" /I""$obj"" /I""$root"" /I""$hostRoot"" /I""$hostRoot\src"" /I""$PSScriptRoot"" /I""$media"" /I""$media\sdk"" /I""$media\av"" /I""$env:ANDROIDDESK_BOOST_INCLUDE"" /I""$ssl\include""")
$nanors="$root\nanors"
$clang=$env:ANDROIDDESK_CLANG_CL
if(!$clang){$clang="$env:ANDROID_HOME\ndk\30.0.16248370\toolchains\llvm\prebuilt\windows-x86_64\bin\clang-cl.exe"}
if(!(Test-Path $clang)){throw 'Set ANDROIDDESK_CLANG_CL to LLVM clang-cl.exe'}
$objs=@('RtspParser.obj','rs.obj','oblas_common.obj','oblas_lite.obj')
$objs+=$enet|ForEach-Object {"$_.obj"}
$cArgs=@('--target=x86_64-pc-windows-msvc /O2 /MD /nologo /c /TC /D_CRT_SECURE_NO_WARNINGS /clang:-MD',
    "/FI""$PSScriptRoot\NanorsWin.h"" /I""$nanors\deps\obl""",
    """$nanors\rs.c"" ""$nanors\deps\obl\oblas_common.c"" ""$nanors\deps\obl\oblas_lite.c""")
[IO.File]::WriteAllLines("$obj\rs.rsp",$cArgs,[Text.UTF8Encoding]::new($false))
$key=(Get-FileHash "$hostRoot\sources.json").Hash+($opts -join '|')+(Get-FileHash "$root\sources.json").Hash+(Get-FileHash "$PSScriptRoot\DeskBinding.h").Hash
$key+=(Get-FileHash "$PSScriptRoot\DeskCapture.h").Hash
$key+=(Get-FileHash "$PSScriptRoot\ShardCheck.h").Hash+(Get-FileHash "$PSScriptRoot\NanorsWin.h").Hash+(Get-FileHash $clang).Hash
$full=!(Test-Path "$obj\inputs.txt") -or ((Get-Content "$obj\inputs.txt" -Raw).Trim() -ne $key)
$build=@()
foreach($path in $files){
    $o=[IO.Path]::GetFileNameWithoutExtension($path)+'.obj'
    $objs+=$o
    if($full -or !(Test-Path "$obj\$o") -or (Get-Item "$obj\$o").LastWriteTime -lt (Get-Item $path).LastWriteTime){$build+="""$path"""}
}
[IO.File]::WriteAllLines("$obj\listener.rsp",($opts+$build),[Text.Encoding]::Unicode)
$old=$env:ANDROIDDESK_VCVARS
try{
    Push-Location $obj
    $env:ANDROIDDESK_VCVARS=$vs.FullName
    if($build.Count){
        $env:ANDROIDDESK_NANORS_COMPILER=$clang
        & $env:ComSpec /d /s /c 'call "%ANDROIDDESK_VCVARS%" >nul && "%ANDROIDDESK_NANORS_COMPILER%" @rs.rsp'
        if($LASTEXITCODE){throw 'nanors failed'}
        $fxc=Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\fxc.exe" |Sort-Object FullName|Select-Object -Last 1
        if(!$fxc){throw 'Windows SDK fxc required'}
        foreach($shader in @{Gamma='passthrough';Linear='linear'}.GetEnumerator()){
            & $fxc.FullName /nologo /T cs_5_0 /E main_cs /I "$root\shaders" /Vn "desk$($shader.Key)" /Fh "desk$($shader.Key).h" "$root\shaders\convert_yuv420_nv12_cs_$($shader.Value).hlsl"
            if($LASTEXITCODE){throw 'Foundation NV12 compute shader failed'}
        }
        & $env:ComSpec /d /s /c 'call "%ANDROIDDESK_VCVARS%" >nul && cl.exe @parser.rsp && cl.exe @listener.rsp'
        if($LASTEXITCODE){throw 'Listener compilation failed'}
    }
    [IO.File]::WriteAllText("$obj\inputs.txt",$key)
    $link="/NOLOGO /DLL /Brepro /OUT:AndroidDesk.Host.dll /MAP:AndroidDesk.Host.map ""$ssl\lib\libcrypto.lib"" ""$ssl\lib\libssl.lib"" crypt32.lib advapi32.lib ws2_32.lib user32.lib bcrypt.lib dnsapi.lib gdi32.lib dxguid.lib d3d11.lib dxgi.lib winmm.lib ole32.lib uuid.lib avrt.lib ksuser.lib ""$opus\bin\Win64\Release\opus.lib"" ""$opus\bin\Win64\Release\opus_sse41.lib"""
    # Standard Xiph 1.3.1 builds provide a single archive, including SIMD code.
    if($env:ANDROIDDESK_OPUS_LIB){
        $archive=(Get-Item -LiteralPath $env:ANDROIDDESK_OPUS_LIB -ErrorAction Stop).FullName
        $link=$link.Replace("""$opus\bin\Win64\Release\opus.lib"" ""$opus\bin\Win64\Release\opus_sse41.lib""","""$archive""")
    }
    [IO.File]::WriteAllLines("$obj\link.rsp",(@($link)+$objs),[Text.Encoding]::Unicode)
    & $env:ComSpec /d /s /c 'call "%ANDROIDDESK_VCVARS%" >nul && link.exe @link.rsp'
    if($LASTEXITCODE){throw 'Listener link failed'}
    Copy-Item AndroidDesk.Host.dll,"$ssl\bin\libcrypto-3-x64.dll","$ssl\bin\libssl-3-x64.dll" -Destination $out
    $license=[IO.Directory]::CreateDirectory("$out\licenses\listener").FullName
    Copy-Item "$PSScriptRoot\Opus-NOTICE.txt" -Destination $license
    Copy-Item "$root\enet\LICENSE" -Destination "$license\enet-LICENSE"
    Copy-Item "$nanors\LICENSE" -Destination "$license\nanors-LICENSE"
    Copy-Item "$hostRoot\licenses\Boost_LICENSE.txt" -Destination $license -Force
    Copy-Item "$ssl\..\info\licenses\LICENSE.txt" -Destination "$license\OpenSSL.txt"
    Copy-Item "$media\sources.json" -Destination "$license\nvenc-sources.json"
    Copy-Item "$root\sources.json","$root\nlohmann\LICENSE.MIT","$PSScriptRoot\Host\LICENSE","$PSScriptRoot\Host\NOTICE" -Destination $license
}finally{
    Pop-Location
    $env:ANDROIDDESK_VCVARS=$old
}
