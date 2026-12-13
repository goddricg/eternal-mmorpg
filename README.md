# Eternal MMORPG

Windows x64 Unity URP client, standalone .NET 10 x64 server and .NET Standard 2.1 shared library. Phase 003 uses TCP v1 per [ADR 001](docs/ADR-001.md). See [handoff](docs/HANDOFF.md).

In PowerShell at the repository root, run:

    . .\Tools\Enter-Development.ps1
    dotnet --list-sdks
    uvx --version

This selects x64 .NET and the local Astral tools for the current process. To restore the previous PATH:

    $env:Path = $env:ETERNAL_PREVIOUS_PATH
    Remove-Item Env:ETERNAL_PREVIOUS_PATH

Open Client in Unity 6000.7.0f1. Start one MCP server per machine from the prepared shell if port 8080 is free:

    uvx --from mcpforunityserver==10.3.0 --python 3.11 mcp-for-unity --transport http --http-url http://127.0.0.1:8080

Use the Unity MCP window to connect the Editor to that local HTTP server. Codex uses http://127.0.0.1:8080/mcp.

## Run on one Windows PC

From the repository root, build the server and copy the shared assembly before opening Unity on a clean checkout. Close the project in Unity before running the batch build.

    . .\Tools\Enter-Development.ps1
    .\Tools\Publish-Server.ps1
    $editor = 'D:\Unity\Editors\6000.7.0f1\6000.7.0f1\Editor\Unity.exe'
    & $editor -batchmode -quit -projectPath "$PWD\Client" -buildTarget Win64 -executeMethod FoundationBuild.Windows -logFile "$PWD\Builds\build.log" | Out-Host

In a first PowerShell window run:

    . .\Tools\Enter-Development.ps1
    .\Builds\Server\EternalServer.exe

In another PowerShell window at the repository root run:

    .\Builds\Client\Eternal.exe -screen-fullscreen 0 -logFile "$PWD\Builds\manual.log"

Use Disconnect and wait for Disconnected, then Reconnect. Verify a new session ID in the log. Close the player and press Ctrl+C in the server window to finish. The default endpoint is 127.0.0.1 port 47777. To change it, pass the same --ip and --port to both executables. Only numeric loopback IPs are accepted. Port 8080 is reserved.

With the server stopped, run the automated two-player check:

    . .\Tools\Enter-Development.ps1
    python Tests/phase003.py

It starts and stops its own server and players. Inspect Builds/server.log and Builds/player0.log and player1.log. The server uses the .NET 10 x64 runtime.
