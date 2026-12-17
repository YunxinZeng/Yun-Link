# AndroidDesk Link 5.4. No elevation or system-wide installation.
[CmdletBinding()]
param([string]$PlatformToolsZip, [string]$ScrcpyZip)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$stage = Join-Path $env:LOCALAPPDATA 'AndroidDesk\ToolCache\5.4'
[void][IO.Directory]::CreateDirectory($stage)
function Get-VerifiedArchive([string]$Name, [string]$Local, [string]$Url, [string]$Expected) {
    if (!$Local) {
        $Local = Join-Path $stage ($Name + '.zip')
        if ((Test-Path -LiteralPath $Local -PathType Leaf) -and (Get-FileHash -LiteralPath $Local).Hash -eq $Expected) { return $Local }
        if (Test-Path -LiteralPath $Local) { throw "Check the cached archive $Local or supply a verified ZIP." }
        Write-Host "Downloading $Url"
        & curl.exe --fail --show-error --silent --location --proto '=https' --proto-redir '=https' --retry 2 --max-time 180 --output $Local $Url
        if ($LASTEXITCODE) { throw "Download failed for $Name" }
    }
    if ((Get-FileHash -LiteralPath $Local -Algorithm SHA256).Hash -ne $Expected) {
        throw "Unexpected $Name archive. Check the version in README.md. No tools were installed."
    }
    return $Local
}
& {
    $adb = Get-VerifiedArchive 'platform-tools' $PlatformToolsZip 'https://dl.google.com/android/repository/platform-tools-latest-windows.zip' '89d108360a3bf2924d3bea837239edaccc22fd6ff5befd3787c4348a9fe4f09d'
    $screen = Get-VerifiedArchive 'scrcpy' $ScrcpyZip 'https://github.com/Genymobile/scrcpy/releases/download/v5.0.1/scrcpy-win64-v5.0.1.zip' 'b12a2c4ee8be317422451fc7dcf8ee20a71b5ea7ef9ad73ddd825a25316227a5'
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $groups = @(
        @{ Archive=$adb; Prefix='platform-tools/'; Dest='adb'; Files=@('NOTICE.txt','source.properties','AdbWinApi.dll','AdbWinUsbApi.dll','adb.exe') }
        @{ Archive=$screen; Prefix='scrcpy-win64-v5.0.1/'; Dest='Screen control miracast'; Files=@('LICENSE.txt','scrcpy-server','disconnected.png','scrcpy.png','libusb-1.0.dll','avcodec-63.dll','avformat-63.dll','avutil-61.dll','SDL3.dll','swresample-7.dll','scrcpy.exe') }
    )
    foreach ($g in $groups) {
        $target = Join-Path $PSScriptRoot $g.Dest
        $dir = [IO.Directory]::CreateDirectory($target)
        if ($dir.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Unexpected link at $target" }
        $zip = [IO.Compression.ZipFile]::OpenRead($g.Archive)
        try {
            foreach ($file in $g.Files) {
                $entry = $zip.GetEntry($g.Prefix + $file)
                if (!$entry) { throw "Missing $file" }
                $dest = Join-Path $target $file
                if (Test-Path -LiteralPath $dest) {
                    $stream = $entry.Open()
                    try { $expected = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
                    finally { $stream.Dispose() }
                    if ((Get-FileHash -LiteralPath $dest).Hash -ne $expected) { throw "Existing file differs. Use a fresh directory: $dest" }
                } else {
                    [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $dest, $false)
                }
            }
        } finally { $zip.Dispose() }
    }
    Write-Host 'Device tools ready. Start AndroidDesk.'
}
