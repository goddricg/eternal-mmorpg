# Eternal MMORPG project instructions

Follow the existing Mew Evolution profile and global instructions. SAN owns design decisions.
Review docs/HANDOFF.md and current scope before changes. Preserve existing work.
Use Unity 6000.7.0f1 URP under Client, .NET 10 x64 under Server, and .NET Standard 2.1 under Shared.
Phase 004 covers two blank maps, movement and camera. Await SAN approval for Phase 005.
Use ADR-001 for loopback TCP. Database choice remains open. Keep server authority and separate client/server processes.
Use original or licensed assets. Keep source art in AssetsSource. Keep generated builds under Builds.
Use local Git only. Exclude secrets, generated caches and logs. Keep Unity asset .meta files.
Bind local tools to loopback. Verify the target project before using MCP. Report observed test results.
