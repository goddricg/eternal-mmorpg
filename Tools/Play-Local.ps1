$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$server = Join-Path $root 'Builds\Server\EternalServer.exe'
$client = Join-Path $root 'Builds\Client\Eternal.exe'
if (!(Test-Path $server) -or !(Test-Path $client)) { throw 'Build both executables first.' }
$listener = Get-NetTCPConnection -LocalPort 47777 -State Listen -ErrorAction SilentlyContinue
if (!$listener) {
    Start-Process $server -WorkingDirectory (Split-Path $server)
} elseif ($listener.LocalAddress -ne '127.0.0.1' -or (Get-Process -Id $listener.OwningProcess).Path -ne $server) {
    throw 'Port 47777 already in use by another listener.'
}
Start-Process $client -ArgumentList '-screen-fullscreen 0 -screen-width 1280 -screen-height 800' -WorkingDirectory (Split-Path $client)
