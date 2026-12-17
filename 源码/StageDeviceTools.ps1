# Local installation only. The source is an explicit AndroidDesk tools directory.
# Never include device history, screenshots, preferences, command wrappers or keys.
param([Parameter(Mandatory=$true)][string]$DeviceToolsRoot,
      [Parameter(Mandatory=$true)][string]$OutputDir)
$ErrorActionPreference = 'Stop'
$source = (Get-Item -LiteralPath $DeviceToolsRoot).FullName
$destination = (Get-Item -LiteralPath $OutputDir).FullName
$screen = 'Screen control miracast'
$media = @('scrcpy-server','LICENSE.txt','scrcpy.png','disconnected.png','libusb-1.0.dll')
foreach ($library in 'avcodec','avformat','avutil','swresample','SDL') {
    $choices = @(Get-ChildItem -LiteralPath (Join-Path $source $screen) -File |
        Where-Object { $_.Name -match "^$library-?[0-9]+\.dll$" })
    if ($choices.Count -ne 1) { throw "Missing or ambiguous scrcpy dependency $library" }
    $media += $choices[0].Name
}
# Place executables last. A running panel may already be waiting for adb.exe.
$media += 'scrcpy.exe'
$platform = @('NOTICE.txt','source.properties','AdbWinApi.dll','AdbWinUsbApi.dll','adb.exe')
$manifest = @(foreach ($name in $media) { Join-Path $screen $name })
$manifest += @(foreach ($name in $platform) { Join-Path 'adb' $name })
$plan = foreach ($relative in $manifest) {
    $src = Join-Path $source $relative
    $dst = Join-Path $destination $relative
    if (!(Test-Path -LiteralPath $src -PathType Leaf)) { throw "Missing device tool $relative" }
    $hash = (Get-FileHash -LiteralPath $src -Algorithm SHA256).Hash
    if ((Test-Path -LiteralPath $dst) -and
        (!(Test-Path -LiteralPath $dst -PathType Leaf) -or (Get-FileHash -LiteralPath $dst).Hash -ne $hash)) {
        throw "Another version exists at $dst. Use a new output directory."
    }
    [pscustomobject]@{ Source=$src; Target=$dst; Relative=$relative; Hash=$hash }
}
foreach ($item in $plan) {
    if (!(Test-Path -LiteralPath $item.Target)) {
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($item.Target))
        [IO.File]::Copy($item.Source,$item.Target,$false)
    }
    if ((Get-FileHash -LiteralPath $item.Target).Hash -ne $item.Hash) { throw "Copy verification failed $($item.Relative)" }
}
Write-Output "Verified $($plan.Count) local device tool files (ADB and scrcpy)."
