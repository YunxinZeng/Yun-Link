param([Parameter(Mandatory)][string]$Tree,[Parameter(Mandatory)][string]$PreviousApk,[string]$BuildTools="36.0.0",[switch]$Release,[switch]$DockPreview)
$ErrorActionPreference="Stop"
$bt=Join-Path $env:ANDROID_HOME "build-tools\$BuildTools"
if ($Release -and $DockPreview){throw "The side-by-side preview is debug only"}
$identity=if($DockPreview){'dev.androiddesk.client.parity.dock'}else{'dev.androiddesk.client.parity'}
$label=if($DockPreview){'Yun Link 底座'}else{'Yun Link'}
$type=if($Release){'Release'}else{'Debug'}
$kind=$type.ToLowerInvariant()
$apk=Join-Path $Tree "app\build\outputs\apk\nonRoot\$kind\app-nonRoot-$kind.apk"
$manifest=Join-Path $Tree "app\build\intermediates\merged_manifests\nonRoot$type\processNonRoot$($type)Manifest\AndroidManifest.xml"
$src=Get-Content -Raw -LiteralPath $manifest
if (!$src.Contains('package="'+$identity+'"') -or (($src -match 'android:debuggable="true"') -eq [bool]$Release) -or
    $src -notmatch 'android:icon="@drawable/desk_logo"' -or $src -notmatch 'android:name="com.limelight.DeskSettings"' -or
    $src -match 'android:(?:name|targetActivity)="[^"]*\.(PcView|AppView|StreamSettings)"'){throw "Unexpected manifest"}
function Get-VerifiedApkSigner([string]$Path){
    $lines=& "$bt\apksigner.bat" verify --print-certs $Path
    if($LASTEXITCODE){throw "Invalid signature"}
    $match=$lines|Where-Object {$_ -match '^Signer #1 certificate SHA-256 digest:'}
    if(!$match){throw "Signer missing"}
    return $match
}
if((Get-VerifiedApkSigner $PreviousApk) -ne (Get-VerifiedApkSigner $apk)){throw "Signer changed"}
if ($DockPreview) {
    foreach ($name in @("DockDesktop","DockPcEntry","DockLinux","DockGuest","DockApkProvider")){
        if (!$src.Contains('android:name="com.limelight.'+$name+'"')) {throw "Missing dock component"}
    }
    if (!$src.Contains('android:versionCode="121531049"')){throw "Unexpected preview version"}
}
$package=& "$bt\aapt.exe" dump badging $apk
if($LASTEXITCODE -or !($package -match "^package: name='$([regex]::Escape($identity))'") -or
    !($package -match "^launchable-activity: name='com\.limelight\.DeskHome'") -or
    !($package -match "^application-label:'$label'")){throw "Unexpected APK identity"}
$icons=& "$bt\aapt.exe" dump resources $apk |Select-String 'drawable/desk_logo'
if(!$icons){throw "Missing Yun Link icon"}
$package | Where-Object {$_ -match '^package:|^application:|^launchable-activity:|^native-code:'}
(Get-FileHash -LiteralPath $apk).Hash
