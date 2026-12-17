param([Parameter(Mandatory=$true)][string]$OutputDir)
$ErrorActionPreference='Stop'
$vs=Get-ChildItem -Path ("${env:ProgramFiles(x86)}\Microsoft Visual Studio\*\*\VC\Auxiliary\Build\vcvars64.bat"),"$env:ProgramFiles\Microsoft Visual Studio\*\*\VC\Auxiliary\Build\vcvars64.bat" -ErrorAction SilentlyContinue | Select-Object -First 1
if(!$vs){throw "MSVC Build Tools x64 required"}
$out=[IO.Directory]::CreateDirectory($OutputDir).FullName
$build=[IO.Directory]::CreateDirectory((Join-Path $env:TEMP ("AndroidDeskBuild-"+[guid]::NewGuid().ToString("N")))).FullName
try{
    Push-Location -LiteralPath $build
    $env:ANDROIDDESK_VCVARS=$vs.FullName
    $core=Join-Path $PSScriptRoot 'Foundation'
    $sources=@('nvenc\frame_budget.cpp','streaming\bitrate.cpp','hdr\dynamic_hdr_selection.cpp','video_hdr_metadata.cpp','nvenc\win\nvenc_dynamic_factory.cpp')
    $sources+=1100,1200,1300,1301 | ForEach-Object {"nvenc\win\impl\nvenc_dynamic_factory_$_.cpp"}
    $argsFile=@('/nologo /MP6 /EHsc /LD /O2 /MT /utf-8 /std:c++20 /bigobj /DNOMINMAX /DWIN32_LEAN_AND_MEAN /Fe:DeskMedia.dll',
        "/I""$core"" /I""$core\sdk"" /I""$core\av"" /FI""$core\src\logging.h""",
        """$PSScriptRoot\Stream.cpp""")
    $argsFile+=$sources | ForEach-Object {"""$core\src\$_"""}
    $argsFile+='/link /Brepro mfplat.lib mfuuid.lib wmcodecdspuuid.lib user32.lib gdi32.lib ole32.lib oleaut32.lib uuid.lib dxguid.lib comsuppw.lib'
    [IO.File]::WriteAllLines("$build\build.rsp",$argsFile,[Text.Encoding]::Unicode)
    & $env:ComSpec /d /s /c 'call "%ANDROIDDESK_VCVARS%" >nul && cl.exe @build.rsp'
    if($LASTEXITCODE){throw 'Media build failed'}
    Copy-Item -LiteralPath "$build\DeskMedia.dll" -Destination $out -Force
}finally{
    Pop-Location
    foreach($f in @('Stream.obj','DeskMedia.dll','DeskMedia.lib','DeskMedia.exp','build.rsp')+@($sources | ForEach-Object {[IO.Path]::GetFileNameWithoutExtension($_)+'.obj'})){
        if(Test-Path -LiteralPath "$build\$f"){Remove-Item -LiteralPath "$build\$f"}
    }
    if(!(Get-ChildItem -Force -LiteralPath $build)){[IO.Directory]::Delete($build,$false)}
}
