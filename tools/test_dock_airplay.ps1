# Run only on a private test LAN, from a fresh, isolated copy of the paired desktop.
# Starts the real receiver briefly. Never clicks a button in a pre-existing window.
param([Parameter(Mandatory)][string]$Desktop)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$exe=(Get-Item -LiteralPath (Join-Path $Desktop 'Yun Link.exe')).FullName
if(Get-Process -Name 'Yun Link' -ErrorAction SilentlyContinue | Where-Object Path -eq $exe){
    throw 'Use an isolated copy. This desktop is already open.'
}
function Get-ReceiverPorts {
    [Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners() |
        Where-Object Port -in 5001,7001,7100 | Select-Object -ExpandProperty Port -Unique
}
if(Get-ReceiverPorts){throw 'An AirPlay port is already in use.'}
function Find-PanelElement([string]$Id){
    $condition=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty,$Id)
    $window.FindFirst([Windows.Automation.TreeScope]::Descendants,$condition)
}
$ready='^\u63a5\u6536\u540d\u79f0\s+\u00b7\s+Yun Link'
$app=Start-Process -WindowStyle Hidden -PassThru -FilePath $exe -WorkingDirectory $Desktop -ArgumentList '--airplay'
try{
    for($i=0;$i -lt 120;$i++){
        Start-Sleep -Milliseconds 250
        $app.Refresh()
        if($app.HasExited){throw 'Test desktop exited early.'}
        if($app.MainWindowHandle -eq [IntPtr]::Zero){continue}
        $window=[Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
        if($window.Current.ProcessId -ne $app.Id){throw 'Window identity changed.'}
        $status=Find-PanelElement 'AirPlayStatus'
        if($status -and $status.Current.Name -match $ready -and (Get-ReceiverPorts) -contains 7001){break}
    }
    $toggle=Find-PanelElement 'AirToggle'
    $quality=Find-PanelElement 'AppleQuality'
    if(!$status -or $status.Current.Name -notmatch $ready -or !$toggle -or !$quality -or $quality.Current.IsEnabled){
        throw "Receiver not ready. $($status.Current.Name)"
    }
    $receiver=Get-Process -Name 'iPhoneMirror.WirelessHost' -ErrorAction Stop | Where-Object Path -eq (Join-Path $Desktop 'Apple\Wireless\iPhoneMirror.WirelessHost.exe')
    if(!$receiver){throw 'Bundled wireless host is missing.'}
    $ports=@(Get-NetTCPConnection -State Listen | Where-Object { $_.OwningProcess -eq $receiver.Id -and $_.LocalPort -in 5001,7001 } |
        Select-Object -ExpandProperty LocalPort -Unique)
    if($ports -notcontains 5001 -or $ports -notcontains 7001){throw "Missing listener: $ports"}
    Write-Output "PASS packaged WPF, quality locked, bundled WirelessHost listening on $ports"
    $toggle.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    for($i=0;$i -lt 80;$i++){
        Start-Sleep -Milliseconds 150
        if($quality.Current.IsEnabled -and !(Get-ReceiverPorts) -and $receiver.HasExited){break}
    }
    if(!$quality.Current.IsEnabled -or (Get-ReceiverPorts) -or !$receiver.HasExited){throw 'Receiver did not shut down cleanly.'}
    Write-Output 'PASS stop button, quality unlocked, receiver exited and ports released'
}finally{
    if(!$app.HasExited){
        $app.Refresh()
        if(!$app.CloseMainWindow() -or !$app.WaitForExit(10000)){Write-Warning "Close isolated test window PID $($app.Id)"}
    }
}
