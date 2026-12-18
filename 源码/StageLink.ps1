# Optional, local-only components. Do not package vendor binaries/model into a public build.
param([Parameter(Mandatory)][string]$OutputDir,[string]$AppleRoot,[string]$AppleSource,[string]$OptiRoot,[string]$Model,[switch]$PublicPackage)
$ErrorActionPreference='Stop'
$out=(Get-Item -LiteralPath $OutputDir).FullName
$screen=Join-Path $out 'Screen control miracast'
function Copy-VerifiedLocalComponent([string]$Source,[string]$Target,[string]$Expected){
    $hash=(Get-FileHash -LiteralPath $Source).Hash
    if($Expected -and $hash -ne $Expected){throw "Unsupported component $([IO.Path]::GetFileName($Source))"}
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Target))
    if(Test-Path -LiteralPath $Target){
        if((Get-FileHash -LiteralPath $Target).Hash -ne $hash){throw "Conflicting component $Target"}
    }else{[IO.File]::Copy($Source,$Target,$false)}
    if((Get-FileHash -LiteralPath $Target).Hash -ne $hash){throw "Copy failed $Target"}
}
if($AppleRoot){
    $apple=(Get-Item -LiteralPath $AppleRoot).FullName
    # Driver setup is invoked only on explicit selection, with a verified helper.
    Copy-VerifiedLocalComponent "$apple\iPhoneMirror.Driver.exe" "$out\Apple\iPhoneMirror.Driver.exe" '765ba07a3fb217c59dec05992edbaba2ae99d3860b03d103c8ded929427ac2b3'
    Copy-VerifiedLocalComponent "$apple\DRIVER_DEPENDENCIES.md" "$out\Apple\DRIVER_DEPENDENCIES.md"
    # Exclude GUI, installer, drivers, configuration switch utility and cloud/update tools.
    Copy-VerifiedLocalComponent "$apple\iPhoneMirror.Core.dll" "$out\Apple\iPhoneMirror.Core.dll" 'f24197ec27a1a0b359a15a94c4a2d4b5050850fe1927ac59b4b446f129e7b121'
    Copy-VerifiedLocalComponent "$apple\Wireless\iPhoneMirror.WirelessHost.exe" "$out\Apple\Wireless\iPhoneMirror.WirelessHost.exe" '6abfe665589c0b4895a8538c603e9f6c7781591c5be34ca9ff1e4eb951574996'
    foreach($name in 'libusb-1.0.dll','libusb0.dll','msvcp140.dll','vcruntime140.dll','vcruntime140_1.dll','LICENSE','THIRD_PARTY_NOTICES.md','licenses\libusb-COPYING.txt','licenses\libusb-win32-COPYING-LGPL.txt'){
        Copy-VerifiedLocalComponent "$apple\$name" "$out\Apple\$name"
    }
    foreach($name in 'airplay2dll.dll','avcodec-58.dll','avutil-56.dll','dnssd.dll','iPhoneMirror.AirPlayControl.dll','msvcp140.dll','swresample-3.dll','swscale-5.dll','vcruntime140.dll','vcruntime140_1.dll'){
        Copy-VerifiedLocalComponent "$apple\Wireless\$name" "$out\Apple\Wireless\$name"
    }
    Copy-VerifiedLocalComponent "$apple\tools\iUsbBridge.runtime.json" "$out\Apple\tools\iUsbBridge.runtime.json" '53f7100278abafbeb563b19b46bea30e7ae86ca802150d625ee2a71dadf1c770'
    foreach($entry in (Get-Content -Raw "$apple\tools\iUsbBridge.runtime.json"|ConvertFrom-Json).files){
        $rel=$entry.path
        if($rel -match '\.\.' -or [IO.Path]::IsPathRooted($rel)){throw 'Bad runtime path'}
        Copy-VerifiedLocalComponent "$apple\tools\$rel" "$out\Apple\tools\$rel" $entry.sha256
    }
    foreach($folder in 'tools\ddi','licenses\device-frames'){
        if($PublicPackage -and $folder -eq 'tools\ddi'){continue}
        foreach($file in Get-ChildItem -LiteralPath "$apple\$folder" -File -Recurse){
            Copy-VerifiedLocalComponent $file.FullName (Join-Path "$out\Apple" $file.FullName.Substring($apple.Length+1))
        }
    }
    foreach($file in Get-ChildItem -LiteralPath "$apple\Wireless\licenses" -File -Recurse){
        Copy-VerifiedLocalComponent $file.FullName (Join-Path "$out\Apple" $file.FullName.Substring($apple.Length+1))
    }
}
if($AppleSource){
    $locked=Get-Content -Raw "$PSScriptRoot\..\tools\apple-frames.lock.json"|ConvertFrom-Json
    if(!$AppleRoot){
        foreach($item in $locked.licenses.PSObject.Properties){
            Copy-VerifiedLocalComponent (Join-Path $AppleSource $item.Name) (Join-Path "$out\Apple\licenses\device-frames" ([IO.Path]::GetFileName($item.Name))) $item.Value
        }
    }
    foreach($item in $locked.frames.PSObject.Properties){
        if($PublicPackage -and $item.Name -ne "config/apple-device-frames.json"){continue}
        Copy-VerifiedLocalComponent (Join-Path $AppleSource $item.Name) (Join-Path "$out\Apple\Frames" ([IO.Path]::GetFileName($item.Name))) $item.Value
    }
}
if($OptiRoot){
    if(!$PublicPackage -and !$Model){throw 'Supply an existing local DLSS-NR model file'}
    if(Test-Path "$screen\winmm.dll"){throw 'Use a clean mirror folder. Do not load the OptiScaler menu shim.'}
    Copy-VerifiedLocalComponent "$OptiRoot\app\nvngx.dll_dlssnr.dll" "$screen\NR\nvngx.dll_dlssnr.dll" '18da64c387da20bbf9f1d7496cf0a73469dacb1f9ca96d7f5d8160b1f3c1e955'
    if(!$PublicPackage){Copy-VerifiedLocalComponent $Model "$screen\NR\nvngx_dlssnr.dll" '2bc19bc09a7b89dd44f73e2ac0108fcc586e2154bdd0830f242f4f040e28789f'}
    Copy-VerifiedLocalComponent "$OptiRoot\源码\LICENSE" "$screen\NR\OptiScaler-LICENSE.txt"
}
