param(
    [ValidateRange(1, 4)]
    [int]$Players = 1
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$server = Join-Path $root 'Builds\Server\EternalServer.exe'
$client = Join-Path $root 'Builds\Client\Eternal.exe'
if (!(Test-Path $server) -or !(Test-Path $client)) { throw 'Build both executables first.' }
$listener = Get-NetTCPConnection -LocalPort 47777 -State Listen -ErrorAction SilentlyContinue
if (!$listener) {
    Start-Process $server -WorkingDirectory (Split-Path $server)
    Start-Sleep -Milliseconds 300
} elseif ($listener.LocalAddress -ne '127.0.0.1' -or (Get-Process -Id $listener.OwningProcess).Path -ne $server) {
    throw 'Port 47777 already in use by another listener.'
}
for ($i = 0; $i -lt $Players; $i++) {
    Start-Process $client -ArgumentList '-screen-fullscreen 0 -screen-width 1024 -screen-height 680' -WorkingDirectory (Split-Path $client)
    if ($i + 1 -lt $Players) { Start-Sleep -Milliseconds 400 }
}
