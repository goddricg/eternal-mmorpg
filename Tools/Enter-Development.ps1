# Dot-source from the project root. Only changes the current PowerShell process.
if (-not (Test-Path Env:ETERNAL_PREVIOUS_PATH)) {
    $env:ETERNAL_PREVIOUS_PATH = $env:Path
}
$dotnetDir = Join-Path $env:ProgramW6432 'dotnet'
$uvDir = 'D:\Unity\Foundation002\uv'
$env:Path = "$dotnetDir;$uvDir;$env:ETERNAL_PREVIOUS_PATH"
