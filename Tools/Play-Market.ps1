param([ValidateRange(1,2)][int]$Players=1, [switch]$Review)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$server=Join-Path $root 'Builds\Server\EternalServer.exe'
$client=Join-Path $root 'Builds\Market\EternalMarket.exe'
if ($Review) { $client=Join-Path $root 'Builds\Market-Review\EternalMarket.exe' }
if (!(Test-Path $server) -or !(Test-Path $client)) { throw 'Build the server and Market preview first.' }
$port=if ($Review) {47812} else {47808}
if (Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue) { throw "Port $port already in use." }
$folder=Join-Path $root ('Builds\market-manual-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $folder | Out-Null
$info=New-Object System.Diagnostics.ProcessStartInfo
$info.FileName=$server
$info.WorkingDirectory=$folder
$info.Arguments="--market-slice --port $port --db preview.db"
$info.UseShellExecute=$false
$info.CreateNoWindow=$true
$info.RedirectStandardInput=$true
$hostProcess=[System.Diagnostics.Process]::Start($info)
try {
    $deadline=(Get-Date).AddSeconds(15)
    do {
        Start-Sleep -Milliseconds 250
        if ($hostProcess.HasExited -or (Get-Date) -gt $deadline) { throw "Preview server did not bind." }
        $listener=Get-NetTCPConnection -LocalPort $port -LocalAddress '127.0.0.1' -State Listen -ErrorAction SilentlyContinue
    } until ($listener -and $listener.OwningProcess -eq $hostProcess.Id)
    $windows=for ($i=0;$i -lt $Players;$i++) {
        $logPath=Join-Path $folder "player$i.log"
        Start-Process -FilePath $client -WorkingDirectory (Split-Path $client) -PassThru -ArgumentList "--port $port -screen-fullscreen 0 -screen-width 1600 -screen-height 900 -logFile ""$logPath"""
    }
    foreach ($window in $windows) { $window.WaitForExit() }
} finally {
    if (!$hostProcess.HasExited) {
        $hostProcess.StandardInput.WriteLine('stop')
        $hostProcess.StandardInput.Flush()
        if (!$hostProcess.WaitForExit(10000)) { Write-Warning 'Server still stopping. Check the preview PID.' }
    }
    $hostProcess.Dispose()
}
