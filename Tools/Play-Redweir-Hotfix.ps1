$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSVersion.Major -eq 5) {
    foreach ($module in 'Microsoft.PowerShell.Management','Microsoft.PowerShell.Utility','NetTCPIP') {
        Import-Module "$PSHOME\Modules\$module\$module.psd1"
    }
}
$pack = (Resolve-Path "$PSScriptRoot\..\Builds\RW001").Path
$env:RE_PROFILE = Join-Path $pack 'Profile\Redweir_C4b.re003'
$env:RE_HASH = 'e90289c67b67e9ba0f7da5eabb6a277483f30850edc7cb601cae33bd13b0ab81'
$port = 48522
$server = Join-Path $pack 'Server\EternalServer.exe'
$game = Join-Path $pack 'Windows\Eternal.exe'
$data = Join-Path $pack 'Data'
if ((Get-FileHash -LiteralPath $env:RE_PROFILE).Hash -ne $env:RE_HASH) { throw 'Incorrect Redweir profile.' }
$clientDll = Join-Path $pack 'Windows\Eternal_Data\Managed\Eternal.Shared.dll'
if ((Get-FileHash $clientDll).Hash -ne (Get-FileHash "$pack\Server\Eternal.Shared.dll").Hash) { throw 'Client and server versions differ.' }
if (!(Test-Path -LiteralPath $game)) { throw 'Missing Redweir Windows player.' }
function Find-RedweirListener {
    $rows = @(Get-NetTCPConnection -State Listen -LocalPort $port -ErrorAction SilentlyContinue)
    if (!$rows.Count) { return $false }
    if ($rows.Count -ne 1 -or $rows[0].LocalAddress -ne '127.0.0.1' -or
        (Get-Process -Id $rows[0].OwningProcess).Path -ne $server) { throw 'Port unavailable.' }
    return $true
}
$mode = "--redweir-gameplay --ip 127.0.0.1 --port $port"
if (!(Find-RedweirListener)) {
    New-Item -ItemType Directory -Force -Path $data | Out-Null
    $arguments = $mode + ' --db "' + $data + '\Redweir.db"'
    $process = Start-Process -FilePath $server -ArgumentList $arguments -WorkingDirectory "$pack\Server" -WindowStyle Hidden -PassThru -RedirectStandardOutput "$data\Server.log" -RedirectStandardError "$data\Server.err"
    for ($attempt=0; $attempt -lt 25; $attempt++) {
        if ($process.HasExited) { throw "Server exited. Check $data\Server.err" }
        if (Find-RedweirListener) { break }
        Start-Sleep -Milliseconds 300
    }
    if (!(Find-RedweirListener)) { throw 'Server is not ready.' }
}
$arguments = $mode + ' -screen-fullscreen 0 -screen-width 1440 -screen-height 900 -logFile "' + $data + '\Player.log"'
Start-Process -FilePath $game -WorkingDirectory "$pack\Windows" -ArgumentList $arguments -WindowStyle Normal
