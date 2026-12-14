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

## Phase 004 — First playable

Publish and build using the commands above. Start EternalServer.exe, then run Eternal.exe in a window. For one-click local testing use Tools/Play-Local.ps1 in PowerShell. The server is authoritative. Each connection shows its own test traveler. Position resets to Map_A on reconnect.

- Left click the ground to walk. Click the gold circle to travel. Map_A is green and Map_B is blue.
- Hold Q and E to orbit up to 90 degrees each way. Confirm your X/Z stays still during rotation, then click another destination.
- Test ten round trips. Check that the abbreviated session stays the same, the spawn is clear of the gate and the traveler stays singular. Disconnect and reconnect to check that a fresh session starts.
- SAN should report movement, camera, sprite and gate usability before acceptance.

With the game server stopped, use python Tests/phase003.py and python Tests/phase004.py. The latter starts two players, projects gate targets to screen and exercises the real ground ray and network loop. Logs go to Builds/world-*.log. Interactive input is a separate human test.

## Phase 005 — Multiplayer & World State

Phase 005 extends TCP v1 with opt-in `SYNC 1` replication while preserving full Phase 003/004 compatibility. See [ADR 001](docs/ADR-001.md) for the 20 Hz world tick, message formats (`SELF`, `MAP`, `SNAP_BEGIN`, `SPAWN`, `SNAP_END`, `UPDATE`, `DESPAWN`), and map isolation rules.

- To launch a local server and two player windows side-by-side for manual multiplayer QA:

      .\Tools\Play-Local.ps1 -Players 2

- Each player receives a deterministic visual color palette bound to their server Entity ID (consistent across every client window); your own character is additionally marked with a subtle ground highlight ring and `You [E<id>-<short>]` nameplate, while remote characters (`E<id>-<short>`) never accept local input, interpolate smoothly, isolate strictly by map (`Map_A` vs `Map_B`), and clear cleanly on map exit, disconnect, timeout, or crash.
- With the game server stopped, run the full automated verification and regression suites:

      . .\Tools\Enter-Development.ps1
      python Tests/phase005.py
      python Tests/phase004.py
      python Tests/phase003.py

  `Tests/phase005.py` exercises both multi-client TCP world-state/security/lifecycle checks and two live compiled `Eternal.exe` instances (`Builds/mp-server.log`, `Builds/mp-player-A.log`, `Builds/mp-player-B.log`). Interactive multiplayer QA by SAN remains a separate manual acceptance gate.

## Phase 006 — Account, Character & Persistence Foundation

Phase 006 adds persistent SQLite storage (`Microsoft.Data.Sqlite`, WAL mode behind `IPersistenceStore` per [ADR 002](docs/ADR-002.md)), PBKDF2-HMAC-SHA256 salted password hashing, sliding-window login rate limiting, character ownership & duplicate-login protection, autosave/transfer/logout/shutdown flushing, and minimal Login/Character Select UI.

- By default, `EternalServer.exe` enforces authentication (`ERROR AUTH` on unauthenticated world/legacy commands) and stores development data in `Builds/Data/eternal-dev.db` (ignored by Git). Legacy Phase 004/005 regression scripts pass `--allow-legacy-unauth` explicitly with isolated temp databases.
- To test interactively with two windows side-by-side:

      .\Tools\Play-Local.ps1 -Players 2

  Register two mock test accounts, create villager characters, enter `Map_A`, walk/cross to `Map_B`, verify consistent per-character colors across both windows, test **Characters** / **Logout** / **Relogin**, and restart `EternalServer.exe` to confirm restored map and coordinates.
- Maintenance CLI commands:

      .\Builds\Server\EternalServer.exe --db Builds\Data\eternal-dev.db --backup Builds\Backups\dev-backup.db
      .\Builds\Server\EternalServer.exe --db Builds\Data\eternal-dev.db --restore Builds\Backups\dev-backup.db

- With the game server stopped, run the full Phase 006 QA and Phase 003–005 regression suites:

      . .\Tools\Enter-Development.ps1
      python Tests/phase006.py
      python Tests/phase005.py
      python Tests/phase004.py
      python Tests/phase003.py

## Phase 007-A — Character Stats Foundation

Phase 007-A implements server-authoritative Character Stats (`STR/AGI/VIT/INT/DEX/LUK`, `HP + SP`, `Base Level`, `class_id = villager`, computed `MaxHp/MaxSp/ATK/DEF`) per [ADR 003](docs/ADR-003.md), non-destructive SQLite Schema Migration `v1 → v2` (`character_stats` with backfill of existing Phase 006 characters), strict rejection of client stat-modification attempts (`ERROR UNAUTHORIZED`), and a compact in-world Debug Stats Panel. All starter numbers remain provisional test values.

- With the game server stopped, run the full Phase 007-A and Phase 003–006 verification suites:

      . .\Tools\Enter-Development.ps1
      python Tests/phase007a.py
      python Tests/phase006.py
      python Tests/phase005.py
      python Tests/phase004.py
      python Tests/phase003.py

## Phase 007-B — Monster & AI Foundation

Phase 007-B implements server-authoritative Monster Definitions (`TestMonster_001` — original procedural placeholder sprite, `PROVISIONAL_TEST_VALUE`), Spawn Manager (`Map_A` safe zone with 0 monsters; `Map_B` prototype test zone with 2 spawn points, `MaximumInstances = 1` each), bounded 20 Hz Finite State Machine AI (`IDLE`, `WANDER`, `RETURN`, deterministic `--monster-seed`), disjoint monster Entity IDs (`>= 100001`), typed TCP v1 monster replication (`MSPAWN`, `MUPDATE`, `MDESPAWN` reconciled atomically inside `SNAP_BEGIN..SNAP_END`), Unity `MonsterView` smooth interpolation & directional facing, and lightweight server performance telemetry (`METRICS`). No combat, damage, EXP, or loot logic is implemented in this phase.

- Optional server test flags: `--monster-seed <int>` (default `202607`), `--monster-idle-ms <int>`, `--monster-respawn-ms <int>`.
- With the game server stopped, run the full Phase 007-B and Phase 003–007-A verification suites:

      . .\Tools\Enter-Development.ps1
      python Tests/phase007b.py
      python Tests/phase007a.py
      python Tests/phase006.py
      python Tests/phase005.py
      python Tests/phase004.py
      python Tests/phase003.py

## Phase 007-C — Server-Authoritative Combat System

Phase 007-C implements server-authoritative click-to-target melee combat (`ICombatActor`, `CombatEngine`, `CombatCalculator` using provisional formula `max(1, ATK - DEF)` per [ADR 003](docs/ADR-003.md)), `PassiveRetaliatory` monster combat AI (`CHASE`, `ATTACK`, `DEAD` + `CombatLeashRadius = 5.5` with tangent gate-detour `RETURN`), safe-zone (`Map_A`) and non-PvP enforcement, atomic single-death & `CombatOutcome` event generation, persisted player death (`HP = 0`) with explicit `RESPAWN` to `Map_A (0, 0)` (full HP/SP restore, zero EXP/item penalty), atomic SQLite position+vitals transactions (Schema v2, no migration required), and minimal Unity combat presentation (crimson target selection ring, monster HP bars, floating damage numbers, hit flash, death tint, and temporary Respawn modal).

- Optional server combat test flags: `--attack-interval-ms <int>` (default `1000`), `--monster-attack-interval-ms <int>` (default `1000`).
- With the game server stopped, run the full Phase 007-C and Phase 003–007-B verification suites:

      . .\Tools\Enter-Development.ps1
      python Tests/phase007c.py
      python Tests/phase007b.py
      python Tests/phase007a.py
      python Tests/phase006.py
      python Tests/phase005.py
      python Tests/phase004.py
      python Tests/phase003.py

## 007-D local progression checks

Use the x64 development shell and the published Windows server and Unity development player. Run the following from the project root. The Python suite opens a visible Unity window for the repaint check. Leave it visible until it exits.

```powershell
. .\Tools\Enter-Development.ps1
dotnet run --project Tests/VitalsOrder
python -B -u Tests/phase007d.py
```

The test uses 127.0.0.1 port 47778 and disposable databases under Builds/phase007d-test. For manual testing use a dedicated database with --db on port 47777, then Tools/Play-Local.ps1 -Players 2. Register two test accounts. Four solo kills in Map_B advance a new character to level 2 at 0/200 with HP/SP restored to 165/65. A bystander earns nothing. Participants share 25 EXP in proportion to effective damage.

For a side build publish the server to Builds/Server-007d-share and set ETERNAL_SIDE_BUILD=1 for the FoundationBuild.Windows Unity process. Launch with .\Tools\Play-Local.ps1 -ShareBuild -Players 2. This uses loopback port 47779 and a separate manual007d-share.db. The default launcher still uses the regular build on 47777.

## Phase 007-E — Item & Ground Loot System

Phase 007-E adds static item & loot table definitions (`Shared/Items.cs`: extensible `ItemCategory` with two provisional prototype materials `TestMaterial_001` at 80% qty `1–3` and `TestMaterial_002` at 25% qty `1` on `TestMonster_001_Loot`), server-authoritative `LootResolver` & `WorldLootManager` (`Server/Loot/*`), additive SQLite WAL Schema Migration `v4 → v5 → v6` (`loot_outcomes` + `world_loot`), single-transaction atomic EXP + Loot kill settlement (`CommitKillSettlement`), map-wide same-map ground loot replication (`LSPAWN`, `LPUBLIC`, `LDESPAWN`), and original procedural ground loot sprites (`Client/Assets/LootSprite.cs`, `LootView.cs`).

- **Loot Visibility, Ownership & Lifetime Rules (SAN-approved 2026-12-14, `PROVISIONAL_TEST_VALUE`)**:
  - **Map-Wide Visibility**: Every player currently on the same map (`Map_B`) sees every dropped item, quantity, owner tag, and countdown timer (`Map_A` stays strictly isolated).
  - **Owner Protection (0–30s)** & **Public Window (31–45s)**: Total ground lifetime is **45 seconds** (`--loot-lifetime-ms`, default `45000`). During the first **30 seconds** (`--loot-protect-ms`, default `30000`), only the Persistent Character ID who dealt the highest Effective Damage (tie-break: first hit) holds pickup rights (`[Yours ...s]` / `[Owner: Name ...s]`). From **31–45s**, the server broadcasts `LPUBLIC` and everyone on the map gains pickup eligibility (`[PUBLIC ...s]`) until `45s` expiration (`EXPIRED`). Actual item pickup into Inventory starts in Phase 007-F.
- Optional server loot test flags: `--loot-seed <int>` (omit in production for CSPRNG), `--loot-protect-ms <int>` (default `30000`), `--loot-lifetime-ms <int>` (default `45000`).
- With the game server stopped, run the Phase 007-E automated verification (uses loopback port `47779` and isolated temp DBs under `Builds/phase007e-test`) and full regression suite:

```powershell
. .\Tools\Enter-Development.ps1
dotnet run --project Tests/VitalsOrder
python -B Tests/phase007e.py
python -B Tests/phase007d.py
python -B Tests/phase007c.py
python -B Tests/phase007b.py
python -B Tests/phase007a.py
python -B Tests/phase006.py
python -B Tests/phase005.py
python -B Tests/phase004.py
python -B Tests/phase003.py
```

- For SAN interactive 2-client manual QA (`.\Tools\Play-Local.ps1 -Players 2`): log in with two mock characters, cross to `Map_B`, kill `TestMonster_001` with Player A and confirm **both Player A and Player B** see the cyan (`TestMaterial_001`) / amber (`TestMaterial_002`) ground loot sprites with owner countdown (`[Yours 29s]` on A, `[Owner: <Name> 29s]` on B), confirm hitting **31s** switches both screens to `[PUBLIC 14s]`, confirm **45s** expires the loot cleanly for everyone, and verify Q/E 180° orbit plus Click-to-Move / Click-to-Target stay unaffected.

## Phase 007-F — Server-Authoritative Inventory & Atomic Item Pickup

Phase 007-F implements private Character Inventory (`Shared/Inventory.cs`, `Server/Inventory/InventoryPlanner.cs`, `Server/Persistence/InventoryPersistence.cs`, `Server/WorldInventory.cs`), additive SQLite WAL Schema Migration `v6 → v7` (`character_inventory_meta`, `character_inventory`, `loot_claims`, and `world_loot.state IN ('ACTIVE', 'EXPIRED', 'CLAIMED')`), typed TCP v1 sync (`GET_INVENTORY`, `PICKUP`, `INVENTORY_BEGIN/ITEM/END`, `INVENTORY_DELTA`, `PICKUP_OK`, `PICKUP_ERR`, `LDESPAWN CLAIMED`), and a toggleable `4×5` IMGUI Inventory Window (`Client/Assets/InventoryUI.cs`).

- **SAN-Approved Inventory & Pickup Rules (`PROVISIONAL_TEST_VALUE`)**:
  - **Capacity (`20` Slots Default)**: Configurable via `--inventory-slots <1..200>` without a Weight System.
  - **Generic Stacking**: Merges stackables into lowest existing partial slots first up to `ItemDefinition.MaxStackSize` (`99` for `TestMaterial_001` & `TestMaterial_002`), overflowing into lowest empty slots (`1` per slot for non-stackables).
  - **Click-to-Pickup (`1.8` Units Range, Auto-Loot OFF)**: Clicking a ground loot sprite within `1.8` units sends `PICKUP`; clicking farther away automatically walks close and triggers `PICKUP` on arrival. Phase 007-E map-wide visibility, `0–30s` owner protection, `31–45s` public unlock, and `45s` expiration remain unchanged.
  - **Strict All-or-Nothing `INV_FULL`**: Single `BEGIN IMMEDIATE` transaction rejects `INV_FULL` cleanly without partial stacking or removing ground loot.
  - **Death Rule**: Zero item loss on Player Death (`Map_A` safe respawn).
  - **Controls**: Press **`I`** (or click the top-left `Inventory (n/20)` button) to open/close the Inventory Grid with procedural icons, quantities, and hover tooltips.

- With the game server stopped, run C# unit/DB tests, Phase 007-F E2E + Unity `--inv-test` (port `47780`, temp DBs under `Builds/phase007f-test`), and all Phase 003–007-E regressions:

```powershell
. .\Tools\Enter-Development.ps1
dotnet run --project Tests/VitalsOrder
python -B Tests/phase007f.py
python -B Tests/phase007e.py
python -B Tests/phase007d.py
python -B Tests/phase007c.py
python -B Tests/phase007b.py
python -B Tests/phase007a.py
python -B Tests/phase006.py
python -B Tests/phase005.py
python -B Tests/phase004.py
python -B Tests/phase003.py
```

- For SAN interactive 2-client manual QA (`.\Tools\Play-Local.ps1 -Players 2`): log in with two mock characters, press **`I`** to inspect the `0/20` inventory grid, kill `TestMonster_001` on `Map_B`, confirm non-owner receives `"ไม่สามารถเก็บไอเท็มได้"` during `0–30s`, hover/click loot to verify the animated hand cursor and minimal item-name ground labels, confirm stack merging and real-time ground despawn on both windows, test **`Q/E` 180° orbit** with Inventory open, confirm **`0` item loss** on Player Death + Respawn to `Map_A`, and confirm inventory items persist across logout/relogin and server restart.

## Phase 007-QA — Integrated Gameplay Loop Validation & Stabilization

Phase 007-QA verifies the full integrated core loop (`Register → Login → Create → Enter World → Move → Map Transfer → Combat → EXP → Level-up → Loot → Pickup → Inventory → Death → Respawn → Logout → Restart → Relogin`), resolves Mew Code Review Findings **A/B/C** (`TryReplayLootClaim` separation + DB distance/alive enforcement, SQLite `BEGIN IMMEDIATE` clock linearization, atomic `HandleGetInventory` lock chaining + monotonic snapshot revision), and instruments P95/P99 tick & memory telemetry (`Server/ServerMetrics.cs`). See [Phase 007-QA Report](docs/PHASE-007-QA-REPORT.md).

```powershell
. .\Tools\Enter-Development.ps1
dotnet run --project Tests/VitalsOrder
python -B Tests/phase007qa.py
python -B -u Tests/phase007_soak.py --duration 300 --clients 6
```

## Redweir 008-A

See [setup and controls](docs/PHASE-008A-MARKET.md) and [runtime evidence](docs/QA-008A.md). Use `Tools/Play-Market.ps1` for the separate street preview after both builds. The Bootstrap game still uses `Tools/Play-Local.ps1`.
