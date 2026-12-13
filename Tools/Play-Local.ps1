param(
    [ValidateRange(1, 4)]
    [int]$Players = 1,
    [switch]$ShareBuild
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$server = Join-Path $root 'Builds\Server\EternalServer.exe'
$client = Join-Path $root 'Builds\Client\Eternal.exe'
$port = 47777
$clientArgs = '-screen-fullscreen 0 -screen-width 1024 -screen-height 680'
if ($ShareBuild) {
    $port = 47779
    $server = Join-Path $root 'Builds\Server-007d-share\EternalServer.exe'
    $client = Join-Path $root 'Builds\Client-007d-share\Eternal.exe'
    $clientArgs += " --port $port"
}
if (!(Test-Path $server) -or !(Test-Path $client)) { throw 'Build both executables first.' }
$listener = Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue
if (!$listener) {
    if ($ShareBuild) {
        Start-Process $server -WorkingDirectory (Split-Path $server) -WindowStyle Hidden -ArgumentList "--port $port --db ..\Data\manual007d-share.db"
    } else {
        Start-Process $server -WorkingDirectory (Split-Path $server) -WindowStyle Hidden
    }
    Start-Sleep -Milliseconds 300
} elseif ($listener.LocalAddress -ne '127.0.0.1' -or (Get-Process -Id $listener.OwningProcess).Path -ne $server) {
    throw "Port $port already in use by another listener."
}
for ($i = 0; $i -lt $Players; $i++) {
    Start-Process $client -ArgumentList $clientArgs -WorkingDirectory (Split-Path $client)
    if ($i + 1 -lt $Players) { Start-Sleep -Milliseconds 400 }
}
