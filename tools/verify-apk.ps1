param([Parameter(Mandatory)][string]$Tree,[Parameter(Mandatory)][string]$PreviousApk,[string]$BuildTools="36.0.0")
$ErrorActionPreference="Stop"
$bt=Join-Path $env:ANDROID_HOME "build-tools\$BuildTools"
$apk=Join-Path $Tree "app\build\outputs\apk\nonRoot\debug\app-nonRoot-debug.apk"
$manifest=Join-Path $Tree "app\build\intermediates\merged_manifests\nonRootDebug\processNonRootDebugManifest\AndroidManifest.xml"
$src=Get-Content -Raw -LiteralPath $manifest
if ($src -notmatch 'package="dev\.androiddesk\.client\.parity"' -or $src -notmatch 'android:debuggable="true"' -or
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
$package=& "$bt\aapt.exe" dump badging $apk
if($LASTEXITCODE -or !($package -match "^package: name='dev\.androiddesk\.client\.parity'") -or
    !($package -match "^launchable-activity: name='com\.limelight\.DeskHome'") -or
    !($package -match "^application-label:'AndroidDesk'")){throw "Unexpected APK identity"}
$icons=& "$bt\aapt.exe" dump resources $apk |Select-String 'drawable/desk_logo'
if(!$icons){throw "Missing AndroidDesk icon"}
$package | Where-Object {$_ -match '^package:|^application:|^launchable-activity:|^native-code:'}
(Get-FileHash -LiteralPath $apk).Hash
