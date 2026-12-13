$ErrorActionPreference = "Stop"
Set-Location "$PSScriptRoot\.."
. .\Tools\Enter-Development.ps1
dotnet publish Server/EternalServer.csproj -c Release --no-self-contained -o Builds/Server
if ($LASTEXITCODE) { throw "Server publish failed" }
Copy-Item Builds/Server/Eternal.Shared.dll Client/Assets/Eternal.Shared.dll
