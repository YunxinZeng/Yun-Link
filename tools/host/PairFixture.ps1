param([Parameter(Mandatory=$true)][string]$VPlus,[Parameter(Mandatory=$true)][string]$OutputDir,
      [string]$KotlinHome="$env:ProgramFiles\Android\Android Studio\plugins\Kotlin\kotlinc",
      [string]$Modules="$env:USERPROFILE\.gradle\caches\modules-2\files-2.1")
$ErrorActionPreference='Stop'
$lib=Join-Path $OutputDir 'AndroidDesk.Host.dll'
if(!(Test-Path -LiteralPath $lib)){throw 'Build -HostCheck first'}
$build=[IO.Directory]::CreateDirectory("$OutputDir\vplus-obj").FullName
py -3 -X utf8 "$PSScriptRoot\extract.py" $VPlus $build
if($LASTEXITCODE){throw 'V+ validation failed'}
$cp=@("org.bouncycastle\bcprov-jdk18on\1.83\*\bcprov-jdk18on-1.83.jar","net.java.dev.jna\jna\5.6.0\*\jna-5.6.0.jar","xpp3\xpp3\1.1.4c\*\xpp3-1.1.4c.jar") | ForEach-Object {
    (Get-Item "$Modules\$_" -ErrorAction Stop | Select-Object -First 1).FullName
}
$classpath=$cp -join ';'
$http=Join-Path $VPlus 'app\src\main\java\com\limelight\nvstream\http'
$files=@("$http\PairingManager.kt","$http\LimelightCryptoProvider.kt","$http\HostHttpResponseException.kt","$build\LimeLog.kt","$build\NvHTTP.kt","$PSScriptRoot\PairFixture.kt")
& java.exe "-Dkotlin.home=$KotlinHome" -cp "$KotlinHome\lib\*" org.jetbrains.kotlin.cli.jvm.K2JVMCompiler -cp $classpath -d "$build\pair.jar" @files
if($LASTEXITCODE){throw 'Offline Kotlin test compilation failed'}
$folder=[IO.Directory]::CreateDirectory("$build\test-"+[Guid]::NewGuid().ToString("N")).FullName
$log="$OutputDir\pair-check.log"
[IO.File]::WriteAllText($log,'')
foreach($mode in 'pair','reload','revoked'){
& java.exe -cp "$build\pair.jar;$KotlinHome\lib\kotlin-stdlib.jar;$classpath" com.limelight.nvstream.http.PairFixtureKt $lib "$VPlus\app\src\androidTest\assets\enrollment" $folder $mode | Tee-Object -FilePath $log -Append
if($LASTEXITCODE){throw "Offline pairing test failed $LASTEXITCODE"}
}
