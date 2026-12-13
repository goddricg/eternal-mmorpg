# Phase 002 handoff

SAN approved the project foundation in Prompt 002. Review before Phase 003.
Design and development history live in [Game Design Record](https://docs.google.com/document/d/1IhXJKNHqxPAYbkV5zEAjlqdAKNo3burfPdZ_UGjmbzI/edit) and [Development Log](https://docs.google.com/document/d/1FaEaqsChwtKX-BPQXo9nThQQOGTD8Y227-crwfSWOTY/edit).

## Windows workstation

- Unity Hub 4.0.3.65535 and Unity CLI 1.3.0. Editor 6000.7.0f1 (ea2b73bb28cf) installed with Unity CLI at D:\Unity\Editors\6000.7.0f1\6000.7.0f1\Editor\Unity.exe. Open by path if Hub has not indexed the custom location.
- URP blank 3D template 17.3.2 from the Editor, Universal Render Pipeline 17.7.0.
- CoplayDev com.coplaydev.unity-mcp v10.3.0, locked Git commit aa5fc638d623f56178d50329d9ad8c541a57fe66. Python server mcpforunityserver 10.3.0 via uvx. Local Codex registration unityMCP.
- Python 3.11.9, Git 2.56.1.windows.2, VS Code 1.134.0, .NET SDK 10.0.400 (win-x64).
- Astral uv and uvx 0.13.15 in D:\Unity\Foundation002\uv. Official Windows x64 ZIP SHA256 acd56d3aa1f34368c52f7f5d3230abdf3e17f43247c396c0096821f5219b5c6c.
- Use the PowerShell environment in README.md. The project script saves the previous PATH in the same process. Server, Shared, Tests and AssetsSource are placeholders.

## Reproduce the development build

Close this project in the interactive Editor first. From the project root in PowerShell:

    . .\Tools\Enter-Development.ps1
    $editor = 'D:\Unity\Editors\6000.7.0f1\6000.7.0f1\Editor\Unity.exe'
    & $editor -batchmode -quit -projectPath "$PWD\Client" -buildTarget Win64 -executeMethod FoundationBuild.Windows -logFile "$PWD\Builds\build.log" | Out-Host

Target: Builds/Client/Eternal.exe. The empty scene intentionally contains no camera or gameplay.

## Validation on 2026-12-13

Unity Personal active. The first build guard checked only the default graphics asset. The template selects PC_RPAsset through the Windows quality level, so the corrected guard checks the active pipeline. The next build succeeded with zero reported errors and warnings. Bootstrap is scene 0, empty and saved.

The x64 development player launched on Direct3D 12 / RTX 3070 Ti and shut down on WM_CLOSE. SHA256 of the tested EXE: 729E4487C655A72B64E6C69E5BBACC3B61FC2B672497017D4F0B624D585EB3AB. Local logs are in D:\Unity\Foundation002 outside Git. The player logged a D3D12 info queue query failure before initializing graphics and input.

MCP over HTTP on 127.0.0.1:8080 returned 29 tools and one Unity instance. Project info confirmed Client / StandaloneWindows64. manage_scene get_active returned Bootstrap, rootCount 0, isDirty false. read_console get filtered to error returned 0 entries. The current Codex session used direct MCP JSON-RPC. Verify native tool discovery in a fresh Codex session. If the foreground server ends, use the README command. With the project closed, the optional Editor argument -executeMethod FoundationSession.Connect opens Bootstrap and connects to an already running local server.

Local Git main has no remote. Author identity was unavailable when preparing the initial commit. Confirm SAN's Git name and email locally before committing.

## Prompt 003 — Phase 002 closure, 2026-12-13

SAN supplied the repository-local Git identity. Checked 84 initial paths and contents, ignore rules and the player SHA-256 against the launch record above. Both Unity credential fields flagged by the initial pattern were empty. No remote configured.
A fresh Codex 0.177.4 app-server returned unityMCP with 48 tools including manage_scene and read_console via mcpServerStatus/list. The existing Desktop thread still has its original tool inventory. The previous live HTTP QA returned Bootstrap and zero Console errors.
The root commit on main records this foundation. Resolve its SHA with git rev-list --max-parents=0 main. Protocol approval is required before networking implementation.

## Phase 003 decision pending

Phase 002 closed on main at be131fec2b9518371c4fa4c24a0ae58b88ef7854. The working tree was clean after the initial commit. See [ADR 001](ADR-001.md) for TCP, WebSocket and UDP comparison. Get-NetTCPConnection and Get-NetUDPEndpoint returned zero matches for 47777. Await SAN protocol selection before implementation.

## Phase 003 — TCP v1, 2026-12-13

SAN approved [ADR 001](ADR-001.md). Branch main, proposal 447dc8f13ac5b84cf797a1ca60c8502abb6b2fef, implementation 79ba9000605480214e5e2f42fd05f3e52b415e26. The Phase 002 executable hash above is historical.
Changed AGENTS.md, README.md, .gitignore, ADR, Eternal.slnx, Server and Shared projects, Client/Assets/LocalConnection.cs and Unity metadata, Tools/Publish-Server.ps1 and Tests/phase003.py. Build the shared DLL before opening Unity after checkout. See README for exact commands.
Ran Tools/Publish-Server.ps1 and FoundationBuild.Windows. Fixed ambiguous Timeout and Ping references before successful builds. Unity reported 0 errors and warnings. Server and Unity input DLLs matched SHA256 23DF11D000C2F68223C24F8102B5DE6AF674577E545E6C3BBA419DA35B66E9CA.
python Tests/phase003.py exited 0. At 06:43 UTC Builds/server.log recorded LISTEN 127.0.0.1:47777, rejection of version, invalid ASCII, malformed commands before and after handshake, oversize and timeout, active=2, PONG, disconnects and STOP active=0. Builds/player0.log and player1.log showed separate Unity processes 5876 and 26840. Session prefixes 4b335968 to 51b8420f and f237ea4f to 0894c604 after graceful reconnect. Automated --session-test exercises the connection loop. Manual button interaction remains unverified. Logs are local and overwritten by a new test run.
Phase 004 awaits SAN approval.

## Phase 004 preflight

Started on clean main fb60e2b2185c8e031b72c80ac359b340d827ce05. SAN approved Phase 004. python Tests/phase003.py passed before edits with two clients and four distinct sessions. Evidence: Builds/004-before/regression.txt. Native MCP confirmed Bootstrap saved and empty. Left click to move, Q/E orbit and click the gold gate are prototype controls.

## Phase 004 implementation

Baseline checkpoint 17b7683. Shared/Map.cs defines two test maps. Server/Player.cs and Program.cs validate MOVE and produce POS. Client/Assets/LocalConnection.cs, PrototypeWorld.cs, Traveler.cs, Resources/Ground.mat, Unity metadata and Editor/FoundationBuild.cs provide runtime movement, presentation and build setup. Tests/phase004.py covers loopback validation and both real clients. README, Tools/Play-Local.ps1 and ADR-001 describe controls and transport.
First run: two players completed ten round trips each with one sprite and one session per client. Phase 003 regression passed. First screenshot capture failed and two obsolete API warnings were observed. Revised capture and sprite counting for retest. Logs in Builds/004-first. SAN manual QA pending.

Second run: the speed check using time.monotonic() failed once. Switched the test clock to time.perf_counter(), kept the same limit and measured 1.0029 units in 0.2007782 seconds. Both client runs and Phase 003 passed. Hidden player framebuffer captures were flat gray, so the test now captures the Unity camera target explicitly. Logs in Builds/004-second.

## Phase 004 final acceptance — PASS, 2026-12-13

SAN confirmed manual left-click walking, Q/E orbit, movement after rotation and both gate directions in the Windows player. Builds/phase004-interactive.txt records A/B/A/B/A in one session. Visible player inspection showed the sprite, feet, blue ground, gate and compact status panel. Hidden-player PNG files remained blank even with the explicit target and are unsuitable as visual evidence.
Implementation on main: 1830fe921a0acdfe99ff20c99843310d358b9a0e. Commands: Tools/Publish-Server.ps1, FoundationBuild.Windows (D:\Unity\Foundation002\phase004-build.log, 0 errors and 0 warnings), python Tests/phase004.py and python Tests/phase003.py (both exit 0). Final world runs 34644 and 40452 completed 20 transitions each with one session and sprite, opposing orbit endpoints and ground rays. Speed sample 1.0011 units in 0.200499 s. Invalid map, stale generation, invalid transfer and boundary checks passed. Builds/world-server.log ends STOP active=0. Builds/phase004-result.txt and phase004-regression.txt summarize results. Native MCP read_console returned 0 errors. Use Tools/Play-Local.ps1 to launch locally. Phase 005 awaits explicit SAN approval.

## Agent Handoff — Mew (Codex) to Mimi (Antigravity), 2026-12-13

- **Date / Time**: 2026-12-13 14:30 +07:00
- **Agent**: Mimi / Antigravity (takeover from Mew / Codex; single-writer rule enforced on `D:\Eternal MMORPG`)
- **Verified Checkpoint Before Takeover**:
  - `main` and `origin/main`: `039b2639f52a83e82f51f1a299f40b00fd6e1dde` (clean)
  - Draft PR #1 (`phase/004a-github-integration`, `origin/phase/004a-github-integration`): `80dc80e66549a81100f1cfa6c9c5130419835aed` (touches only `THIRD-PARTY-NOTICES.md` and `docs/HANDOFF.md`; left untouched and unmerged pending SAN approval)
  - Local `.git/info/exclude` rule protecting `/REPO GITHUB & PAT.txt` preserved and credential file unopened.
  - Native Antigravity `unityMCP` verified against `D:/Eternal MMORPG/Client` (`Unity 6000.7.0f1`, `StandaloneWindows64`, active scene `Bootstrap`, `rootCount=0`, `isDirty=false`, `read_console` 0 errors); zero changes to Codex config.
  - Toolchain verified via `Tools/Enter-Development.ps1`: `.NET SDK 10.0.400`, `Python 3.11.9`, `uvx 0.13.15`.
  - **Preflight Regression on `feature/005-multiplayer` (branched from `main` `039b2639`)**: `python Tests/phase003.py` exit 0 (4 distinct sessions across PIDs 24476/29872) and `python Tests/phase004.py` exit 0 (speed 1.0028 in 0.20076s; PIDs 47396/10188 completed 20 transfers each).
  - **Drive Access Limitation**: Connected `gdrive` account (`mtiya.4eve@gmail.com`) returned HTTP 404 (`File not found`) for Project Folder `1hluD2b1F-W5O91xCBrmK4egf6cODH1z3` and the three Drive docs; repository documents (`AGENTS.md`, `README.md`, `docs/HANDOFF.md`, `docs/ADR-001.md`) served as Source of Truth with no assumptions invented.

## Phase 005 — Multiplayer & World State (Automated QA PASS; SAN Manual QA Pending), 2026-12-13

- **Date / Time**: 2026-12-13 14:47 +07:00
- **Agent**: Mimi / Antigravity
- **Current Phase**: Phase 005 — Multiplayer & World State
- **Git Branch / Implementation Commit SHA**: `feature/005-multiplayer` (base `main` `039b2639f52a83e82f51f1a299f40b00fd6e1dde`, implementation commit `041773916ddf7b792286163579953154495d5617`)
- **Completed Work**:
  - **Authoritative World State (`Server/WorldState.cs`, `Server/Player.cs`, `Server/Program.cs`)**: Lock-guarded `WorldState` owning monotonic `EntityId`, session-to-entity mapping, short tags (`E<id>-<session4>`), per-map membership, movement state, and 20 Hz (`50 ms`) simulation tick + on-demand stepping for exact Phase 004 timing compatibility. Per-client bounded FIFO outbound channels (`Channel<string>`, capacity 512) isolate slow/stalled clients.
  - **Backward-Compatible TCP v1 Sync Protocol (`Shared/Protocol.cs`, `Shared/WorldProtocol.cs`, `docs/ADR-001.md`)**: Preserves `HELLO 1`, `WELCOME`, `PING`/`PONG`, `BYE`, `STATE`, and `MOVE` Base Mode verbatim; adds opt-in `SYNC 1`, `SNAPSHOT`, and map-scoped `SELF`, `MAP`, `SNAP_BEGIN`, `SPAWN`, `SNAP_END`, `UPDATE`, and `DESPAWN` (`MAP`/`DISCONNECT`/`TIMEOUT`/`LOST`/`INVALID`) messages with monotonic server `<tick>`.
  - **Unity Remote Rendering & Smooth Interpolation (`Client/Assets/LocalConnection.cs`, `PrototypeWorld.cs`, `RemotePlayerView.cs`, `Traveler.cs`)**: Dedicated full-duplex TCP reader/writer with main-thread event queue; distinct cyan/violet remote traveler sprite vs gold/crimson local traveler; zero input/colliders on remotes; smooth dead-reckoning + exponential visual interpolation; immediate deactivation before `Destroy()` to eliminate 1-frame despawn ghosts; atomic snapshot reconciliation on map entry; floating entity nameplates and compact peer counter; optional `-Players 2` parameter in `Tools/Play-Local.ps1`.
  - **Automated QA (`Tests/phase005.py`)**: Full protocol + security + lifecycle suite plus live two-instance compiled Unity Windows client multiplayer choreography (`--mp-test --mp-role A|B`).
- **Changed Files**:
  - Added: `Shared/WorldProtocol.cs`, `Server/WorldState.cs`, `Client/Assets/RemotePlayerView.cs`, `Client/Assets/RemotePlayerView.cs.meta`, `Tests/phase005.py`
  - Modified: `Shared/Protocol.cs`, `Server/Player.cs`, `Server/Program.cs`, `Client/Assets/LocalConnection.cs`, `Client/Assets/PrototypeWorld.cs`, `Client/Assets/Traveler.cs`, `Tools/Play-Local.ps1`, `docs/ADR-001.md`, `README.md`, `docs/HANDOFF.md`
- **Actual Test Evidence**:
  - `Tools/Publish-Server.ps1`: exit 0 (`Eternal.Shared.dll` SHA-256 `17924C3531C8FA3E4D7987E81BD5EB477EACEA2D9EA9700E7B3A5CF96A7451B4` matches across `Builds/Server`, `Client/Assets`, and `Builds/Client/Eternal_Data/Managed`; `EternalServer.exe` SHA-256 `760515EDD3E0B53F052BD0F3AC2AFA7515C154771CA4B7B45A9FD7A022616682`).
  - `FoundationBuild.Windows` (Unity 6000.7.0f1): `Succeeded, errors=0, warnings=0` (`Assembly-CSharp.dll` SHA-256 `A8F632168B5E07562A7FD5C5AA2392E3FF44E4334C753F5F8A5F43776E4AE97C`; Unity MCP `read_console` returned 0 errors/warnings).
  - `python Tests/phase005.py`: exit 0 — verified mutual visibility in `Map_A` (`E1-2798`, `E2-9852`), live bidirectional movement (`12` & `10` UPDATE frames + stop), cross-map despawn & strict map isolation, `Map_B` reunion, 3 extra crossings (gen 0..4) with session preservation & zero duplicates, isolation of malformed/spoofed/oversize client traffic (`ERROR VERSION`, `ERROR INVALID`, `ERROR MOVE`, `ERROR SIZE`), graceful `DISCONNECT`, reconnect with fresh `EntityId` (`E11-2d49`), abrupt drop `LOST`, idle `TIMEOUT`, and live 2-instance `Eternal.exe` runs (`role=A` PID 25692, `role=B` PID 8152: `localSprites=1`, `totalSprites=2` together / `totalSprites=1` isolated & after disconnect, interpolated travel `2.92` / `1.24`, zero exceptions, `Builds/mp-server.log` ends `STOP active=0`).
  - `python Tests/phase004.py` regression: exit 0 — speed `1.0028` units in `0.200685 s`; PIDs 996 and 41280 completed 10 round trips (20 transfers each, 40 total) with single session and single local sprite.
  - `python Tests/phase003.py` regression: exit 0 — all 5 protocol rejections passed; PIDs 34468 and 22868 completed 2 distinct sessions each (`active=2`, `STOP active=0`).
- **Known Issues**:
  - Google Drive docs (`1hluD2b1F-W5O91xCBrmK4egf6cODH1z3` and linked Docs) returned HTTP 404 under `mtiya.4eve@gmail.com`; Markdown Handoff/DevLog report provided to SAN for manual paste or Drive sharing update.
  - Interactive two-window manual QA by SAN (`.\Tools\Play-Local.ps1 -Players 2`) has not yet been signed off.
- **Remaining Tasks**:
  - SAN reviews and approves merge of Draft PR #1 (`phase/004a-github-integration`) if desired.
  - SAN runs manual two-window multiplayer QA (`.\Tools\Play-Local.ps1 -Players 2`) and confirms smooth movement, visibility, map isolation, and disconnect/reconnect UX.
  - SAN / Mew review and approve Phase 005 Draft PR before merging into `main`.
- **Next Authorized Action**:
  - Wait for SAN manual multiplayer QA acceptance and PR merge approval. Do not begin Phase 006 until SAN grants explicit approval.
