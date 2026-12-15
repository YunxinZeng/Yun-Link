param([Parameter(Mandatory=$true)][string]$InstallDir)
$ErrorActionPreference='Stop'
$ProgressPreference='SilentlyContinue'
$stage=Join-Path ([IO.Path]::GetTempPath()) ('AndroidDesk-'+[guid]::NewGuid())
New-Item -ItemType Directory -Path $stage | Out-Null
try {
    $zip=Join-Path $stage 'platform-tools.zip'
    Invoke-WebRequest -UseBasicParsing 'https://dl.google.com/android/repository/platform-tools-latest-windows.zip' -OutFile $zip -TimeoutSec 120
    Expand-Archive -LiteralPath $zip -DestinationPath $stage
    $tools=Join-Path $stage 'platform-tools'
    if (!(Test-Path -LiteralPath (Join-Path $tools adb.exe))) { throw 'ADB missing from Google download' }
    $destination=Join-Path $InstallDir 'adb'
    New-Item -ItemType Directory -Path $destination -Force | Out-Null
    Get-ChildItem -LiteralPath $tools -File | Copy-Item -Destination $destination -Force
} catch {
    Write-Error $_ -ErrorAction Continue
    exit 1
}
