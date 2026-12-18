param([Parameter(Mandatory)][string]$OutputDir)
$ErrorActionPreference='Stop'
$vc=Get-ChildItem -Path ("$env:ProgramFiles\Microsoft Visual Studio\*\*\VC\Auxiliary\Build\vcvars64.bat"),([Environment]::GetFolderPath('ProgramFilesX86')+"\Microsoft Visual Studio\*\*\VC\Auxiliary\Build\vcvars64.bat") -ErrorAction SilentlyContinue | Select-Object -First 1
$fxc=Get-ChildItem ([Environment]::GetFolderPath('ProgramFilesX86')+"\Windows Kits\10\bin\*\x64\fxc.exe") |Sort-Object FullName|Select-Object -Last 1
if(!$fxc -or !$vc){throw 'MSVC + Windows SDK required'}
$out=[IO.Directory]::CreateDirectory($OutputDir).FullName
$work=[IO.Directory]::CreateDirectory("$out\nr-obj").FullName
$prev=$env:LINKDESK_VCVARS
try {
    Push-Location $work
    $env:LINKDESK_VCVARS=$vc.FullName
    foreach($name in 'Prepare','Resolve'){
        $id='nr_'+$name.ToLowerInvariant()
        & $fxc.FullName /nologo /O3 /T cs_5_0 /E $name /Vn $id /Fh "$id.h" "$PSScriptRoot\DeskNr.hlsl"
        if($LASTEXITCODE){throw 'Shader compile failed'}
    }
    $opts=@('/nologo /LD /O2 /EHsc /MT /utf-8 /std:c++20 /DNOMINMAX /DWIN32_LEAN_AND_MEAN /I. /sourceDependencies DeskNr.deps.json',
        """$PSScriptRoot\DeskNr.cpp""",'/link /Brepro /OUT:LinkDesk.NR.dll d3d12.lib dxgi.lib advapi32.lib')
    [IO.File]::WriteAllLines("$work\build.rsp",$opts,[Text.Encoding]::Unicode)
    & $env:ComSpec /d /s /c 'call "%LINKDESK_VCVARS%" >nul && cl.exe @build.rsp'
    if($LASTEXITCODE){throw 'NR build failed'}
    Copy-Item LinkDesk.NR.dll -Destination $out
}finally{
    Pop-Location
    $env:LINKDESK_VCVARS=$prev
}
