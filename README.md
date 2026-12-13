# Eternal MMORPG

Windows x64 Unity URP client, standalone .NET 10 x64 server and .NET Standard 2.1 shared library. Phase 002 prepares the client only. See [handoff](docs/HANDOFF.md).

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
