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

## Phase 004-A — Private GitHub integration preflight, BLOCKED, 2026-12-13

Requested remote: `goddricg/eternal-mmorpg`, private, default branch `main`. The approved gameplay checkpoint remains `039b2639f52a83e82f51f1a299f40b00fd6e1dde` on local `main`. At preflight, `main` was clean and had no remote. GitHub connector identity was `goddricg`; `get_repo` returned 404 for the requested name. GitHub CLI is not installed. Git Credential Manager lists a cached `goddricg` account, but this session could not complete a local authenticated create-repository request. The GitHub connector has no repository-creation action, and native browser control is unavailable while the Edge windows are minimized. No repository was created, no origin was added and no push was attempted.

Repository audit covered all seven reachable commits and 121 unique reachable blobs (346,538 bytes of unique blob payloads); the current tree has 106 tracked files and its largest file is 41,005 bytes. No file exceeds 50 MiB. The Git object database contains 186 objects, including six unreachable blobs (all under 9 KiB); reachable and unreachable blobs were scanned for private-key, common GitHub/AWS/Google token and credential-assignment patterns with no matches. Dedicated scanners such as Gitleaks, TruffleHog and detect-secrets are not installed. `Builds/`, Unity `Library/`, `Temp/`, `Logs/`, and .NET `bin/obj` outputs are ignored and absent from tracked history. There were no untracked non-ignored files before this documentation branch.

Asset inventory found Unity project configuration, C# prototype code and Unity's URP tutorial content; no Ragnarok Online art, audio or model files were found in tracked files. The only tracked image is the URP template icon. Its source archive includes a Unity Companion License notice. The missing notice is now recorded in [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md). The MCP package is referenced at a pinned upstream tag/commit and is not vendored.

To continue, create the requested empty private repository at <https://github.com/new> while signed in as `goddricg`; leave README, license and `.gitignore` initialization unchecked so the remote starts empty. Then restore the GitHub browser window or tell Mew when the empty repository exists. Verify the private visibility and `main` default branch before adding `origin`. Push the approved `039b2639f52a83e82f51f1a299f40b00fd6e1dde` gameplay checkpoint without force; confirm the remote SHA and visibility. Use separate agent branches and Pull Requests for follow-up work. Phase 005 remains unauthorized.

## Phase 004-A — Private GitHub integration completed, PASS, 2026-12-13

This entry supersedes the earlier blocked preflight above; the block was resolved after SAN created the repository and Git Credential Manager authenticated Git operations. Verified repository URL: <https://github.com/goddricg/eternal-mmorpg>. GitHub metadata reports `visibility=private`, `default_branch=main`, and push/admin permission for `goddricg`.

Local `origin` is `https://github.com/goddricg/eternal-mmorpg.git`. The repository was empty before the first push. Pushed only the SAN-approved Phase 004 gameplay checkpoint `039b2639f52a83e82f51f1a299f40b00fd6e1dde` to `refs/heads/main` with a normal non-force push. `git ls-remote` read back the same SHA at remote `main`; GitHub metadata confirms `main` remains the default branch. No Build, Library, Temp, Logs, credentials or untracked local files were pushed.

The documentation and Unity template asset notice are on the separate `phase/004a-github-integration` branch. For Codex, Antigravity and Mew Dot handoffs, branch from the latest `main`, push each agent's work branch, and open a Pull Request targeting `main`. SAN reviews and approves before merging. No branch protection settings were changed. Draft Pull Request #1 is open for SAN review and remains unmerged. Phase 005 has not started.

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
  - **Drive Access Resolution**: Connected `goddricg@gmail.com` to Antigravity `gdrive` plugin, verified `Game Design Record`, `Development Roadmap`, and `Development Log` (Revision 16 → 17) directly against repository state.

## Phase 005 — Multiplayer & World State (Automated QA PASS), 2026-12-13

- **Date / Time**: 2026-12-13 14:47 +07:00
- **Agent**: Mimi / Antigravity
- **Current Phase**: Phase 005 — Multiplayer & World State
- **Git Branch / Implementation Commit SHA**: `feature/005-multiplayer` (base `main` `039b2639f52a83e82f51f1a299f40b00fd6e1dde`, implementation commit `041773916ddf7b792286163579953154495d5617`)
- **Completed Work**:
  - **Authoritative World State (`Server/WorldState.cs`, `Server/Player.cs`, `Server/Program.cs`)**: Lock-guarded `WorldState` owning monotonic `EntityId`, session-to-entity mapping, short tags (`E<id>-<session4>`), per-map membership, movement state, and 20 Hz (`50 ms`) simulation tick + on-demand stepping for exact Phase 004 timing compatibility. Per-client bounded FIFO outbound channels (`Channel<string>`, capacity 512) isolate slow/stalled clients.
  - **Backward-Compatible TCP v1 Sync Protocol (`Shared/Protocol.cs`, `Shared/WorldProtocol.cs`, `docs/ADR-001.md`)**: Preserves `HELLO 1`, `WELCOME`, `PING`/`PONG`, `BYE`, `STATE`, and `MOVE` Base Mode verbatim; adds opt-in `SYNC 1`, `SNAPSHOT`, and map-scoped `SELF`, `MAP`, `SNAP_BEGIN`, `SPAWN`, `SNAP_END`, `UPDATE`, and `DESPAWN` (`MAP`/`DISCONNECT`/`TIMEOUT`/`LOST`/`INVALID`) messages with monotonic server `<tick>`.
  - **Unity Remote Rendering & Smooth Interpolation (`Client/Assets/LocalConnection.cs`, `PrototypeWorld.cs`, `RemotePlayerView.cs`, `Traveler.cs`)**: Dedicated full-duplex TCP reader/writer with main-thread event queue; deterministic per-entity color palettes (consistent across every client window) plus local ground highlight ring; zero input/colliders on remotes; smooth dead-reckoning + exponential visual interpolation; immediate deactivation before `Destroy()` to eliminate 1-frame despawn ghosts; atomic snapshot reconciliation on map entry; floating entity nameplates and compact peer counter; optional `-Players 2` parameter in `Tools/Play-Local.ps1`.
  - **Automated QA (`Tests/phase005.py`)**: Full protocol + security + lifecycle suite plus live two-instance compiled Unity Windows client multiplayer choreography (`--mp-test --mp-role A|B`).

## Phase 005 final acceptance — PASS, 2026-12-13

- **Date / Time**: 2026-12-13 15:41 +07:00
- **Agent**: Mimi / Antigravity
- **SAN Manual QA**: SAN tested two live Windows player windows via `Tools/Play-Local.ps1 -Players 2` (`EternalServer` PID 34348, clients PIDs 36052/29876) and confirmed real-time mutual visibility and synchronized movement, identifying one visual identity issue where palette color followed local-vs-remote perspective instead of player entity identity.
- **Per-Player Identity Fix (`46dd2f3`)**: Refactored `Traveler.cs`, `RemotePlayerView.cs`, and `PrototypeWorld.cs` so each player's visual color palette is deterministically bound to their server `EntityId` across every connected client (4 palettes) while marking the local traveler with a ground ring and `You [...]` nameplate; extended `Tests/phase005.py` to assert cross-client palette equality (`13 -> palette 0`, `14 -> palette 1` identically on both windows).
- **Final Pre-Merge Verification**:
  - Unity batch build `FoundationBuild.Windows`: `Succeeded, errors=0, warnings=0` (`Builds/phase005-identity-build.log`).
  - `python Tests/phase005.py`: exit 0 — all 12 QA checks + cross-client identity consistency (`PIDs 33528/41968`, `13->palette 0`, `14->palette 1`, `STOP active=0`).
  - `python Tests/phase004.py`: exit 0 — speed `1.003` u in `0.200730 s`, PIDs 44092/2476 (40 transfers total).
  - `python Tests/phase003.py`: exit 0 — 5 rejections + PIDs 400/34912 (4 sessions, `STOP active=0`).
- **PR Merge Sequence (SAN Approved)**:
  - PR #1 (`phase/004a-github-integration`) merged into `main` at `4ca1503ba592411fec6b22ad63f046c72a10a333`, preserving `THIRD-PARTY-NOTICES.md` and Phase 004-A history.
  - Merged `origin/main` into `feature/005-multiplayer` preserving 100% of Phase 004-A, `THIRD-PARTY-NOTICES.md`, and Phase 005 records prior to PR #2 merge.
  - SAN approved Phase 006 and selected **SQLite** (WAL mode behind a provider-swappable persistence layer, per ADR-002) as the local prototype database engine.
  - PR #2 merged into `main` at `635951e6c63e731c789cc90212a02ad9d85538f7`.

## Phase 006 — Account, Character & Persistence Foundation (Automated QA PASS; SAN Manual QA & PR Review Pending), 2026-12-13

- **Date / Time**: 2026-12-13 16:04 +07:00
- **Agent**: Mimi / Antigravity
- **Current Phase**: Phase 006 — Account, Character & Persistence Foundation
- **Git Branch / Checkpoints**:
  - Base approved `main`: `635951e6c63e731c789cc90212a02ad9d85538f7`
  - Branch: `feature/006-account-character-persistence`
  - Checkpoint 1 (`494a5574f9221cc5ea6f9f8bea3afec4d995cd13`): ADR-002 SQLite persistence architecture, DB/WAL/SHM/backup ignore rules, TCP v1 auth/character protocol (`Shared/AccountProtocol.cs`)
  - Checkpoint 2 (`739bd241d6a127ec3c0d1302ce8d7ac4ccd7ec85`): `Microsoft.Data.Sqlite` 11.0.1 WAL `SqlitePersistenceStore` behind `IPersistenceStore`, PBKDF2-HMAC-SHA256 (`310,000` iterations, unique CSPRNG salt, constant-time verify), sliding-window login rate limiter, ownership checks, duplicate-character login lock, autosave/transfer/logout/shutdown flush, `--backup`/`--restore` maintenance commands, and auth-enforced default server mode (`--allow-legacy-unauth` strictly opt-in for legacy regression tests)
  - Checkpoint 3 (`7702ebc1a390175939614240f029c4d23477f4e6`): Minimal Unity Login/Register & Character Select UI (`Client/Assets/AuthLobbyUI.cs` + `.meta`), full-duplex auth/lobby commands in `LocalConnection.cs` & `PrototypeWorld.cs`, persistent character-bound palette identity in `Traveler.cs` & `RemotePlayerView.cs`
- **Actual Test Evidence**:
  - `Tools/Publish-Server.ps1`: exit 0 (`Eternal.Shared.dll` SHA-256 `03BA26FF89346102944541C0509DEE86CE6A3E0577106525C935265508ED8C56`, `EternalServer.exe` SHA-256 `16B5D7FB0F7F8D0179BADCA1E6F75E3E19BA3E87C28CE08908D511DE338E7F70`).
  - Unity batch build `FoundationBuild.Windows` (`Builds/phase006-build.log`): `Succeeded, errors=0, warnings=0`; `AuthLobbyUI.cs.meta` generated and tracked.
  - `python Tests/phase006.py`: exit 0 — verified all 19 QA gates on isolated test DBs (`Builds/phase006-test/`): unauthenticated legacy/world blocking (`ERROR AUTH`), registration + PBKDF2 unique salts + `schema_migrations v1`, duplicate username rejection, wrong/right password + sliding-window rate limiting, character creation/duplicate/slot limit, cross-account ownership rejection (`CHAR_ERR UNAUTHORIZED`), separated `EntityId`/`CharacterId`/`SessionId`, authenticated multiplayer visibility, duplicate character simultaneous login protection (`CHAR_ERR IN_USE`), autosave position persistence, live online SQLite backup (`integrity_check=ok`), immediate map-transition persistence, logout/relogin position restoration, zero plaintext passwords in server logs, server restart restoration + idempotent migration, future schema fail-closed guard, backup restore rollback, hard-kill crash recovery (`integrity_check=ok`, committed transfer survived, uncommitted post-transfer walk lost within autosave window — measured honest boundary), corrupted coordinate sanitization to `Map_A (0,0)`, read-only DB write-failure isolation (`AUTH_ERR STORAGE`, zero crash), and live compiled `Eternal.exe` E2E (`unityplayer`/`UnityHero` registered, crossed to `Map_B (1.5, 2.0)`, logged out, survived server restart, restored exact state with `localSprites=1` and 0 exceptions).
  - `python Tests/phase005.py` regression: exit 0 — all 12 checks + live Unity PIDs 4688/25380 + cross-client visual identity (`13->palette 0`, `14->palette 1`).
  - `python Tests/phase004.py` regression: exit 0 — speed `1.0036` u / `0.200837 s`, PIDs 21512/32424 (40 transfers).
  - `python Tests/phase003.py` regression: exit 0 — 5 rejections + PIDs 4044/18296 (4 sessions, `STOP active=0`).
  - Secret & hygiene scan: 0 hits across all 25 modified/added files; `.git/info/exclude` intact; no DB/WAL/SHM/Build/credential files staged.
- **Known Issues / Scope Notes**:
  - Loopback-only (`127.0.0.1`) with mock test accounts in Phase 006; TLS 1.3 (`SslStream`) required before any non-loopback or public server exposure (recorded in `docs/ADR-002.md`).
  - Interactive manual QA by SAN (`.\Tools\Play-Local.ps1 -Players 2`) and code review by Mew / SAN pending before merging Draft PR #3.
- **SAN Manual QA — PASS (2026-12-13 16:49 +07:00)**:
  - SAN interactively tested two live Windows client windows (`Eternal` PIDs 1824/37784, `EternalServer` PID 44016) and confirmed distinct per-character visual identity bound to each character across both windows and exact saved-position restoration after Logout → Relogin.
- **Draft Pull Request #3 (Open & Verified)**:
  - URL: <https://github.com/goddricg/eternal-mmorpg/pull/3>
  - Title: `Phase 006: Account, Character & Persistence Foundation (Draft)`
  - Branches: `main` (`635951e6`) ← `feature/006-account-character-persistence`
  - Status: `open`, `draft=true`, `merged=false`
- **Next Authorized Action**:
  - Mew (ChatGPT / Mew Dot) reviews Draft PR #3 (<https://github.com/goddricg/eternal-mmorpg/pull/3>) and await explicit SAN approval to merge PR #3 into `main`. Do not start Phase 007 until SAN approves.

## Phase 006 final acceptance — PASS, 2026-12-13

- **Date / Time**: 2026-12-13 17:04 +07:00
- **Agent**: Mimi / Antigravity (`Gemini Neon`)
- **Merge Confirmation**: PR #3 (`feature/006-account-character-persistence` → `main`) approved by SAN and merged cleanly with 0 conflicts at `72879eb82cc2b2ef6b3282eece0698f2829bf43f`.
- **Design Approval Gate**: SAN approved ADR-003 and Option A for all 7 Design Gate choices (D1–D7, recorded in Google Drive `Game Design Record` Revision 11 and `Development Roadmap` Revision 4), authorizing **Phase 007-A only** (`feature/007a-character-stats`).

## Phase 007-A — Character Stats & Attributes Foundation (Automated QA PASS; SAN Manual QA & PR Review Pending), 2026-12-13

- **Date / Time**: 2026-12-13 17:11 +07:00
- **Agent**: Mimi / Antigravity (`Gemini Neon`)
- **Current Phase**: Phase 007-A — Character Stats & Attributes Foundation
- **Git Branch**: `feature/007a-character-stats` (branched from approved `main` `72879eb82cc2b2ef6b3282eece0698f2829bf43f`)
- **Completed Work**:
  - **Architecture (`docs/ADR-003.md`, `docs/ADR-001.md`)**: Finalized 3-layer static/persistent/runtime gameplay architecture, SAN's D1–D7 Design Gate decisions (provisional test values explicitly separated from final game balance), and read-only `STATS` / `GET_STATS` protocol extension.
  - **Shared Stats Core (`Shared/CharacterStats.cs`, `Shared/Protocol.cs`)**: Pure `.NET Standard 2.1` (zero Unity dependencies) `CharacterClassCatalog` (`villager` default; extensible for Phase 009 Blade/Spear Cadets), `BaseStats` (`STR/AGI/VIT/INT/DEX/LUK`, `[1..999]`), `DerivedStats` (`MaxHp/MaxSp/Attack/Defense/MoveSpeed`), pure `StatCalculator.Compute`, `CharacterStatsSnapshot`, and `StatsProtocol` (including forbidden client stat-mutation detection).
  - **SQLite Migration `v1 → v2` & Server Authority (`Server/Persistence/*`, `Server/StatsValidator.cs`, `Server/Player.cs`, `Server/WorldState.cs`, `Server/Program.cs`)**: Non-destructive transactional Migration v2 adding `character_stats` and backfilling existing Phase 006 characters with villager defaults (`Lv 1`, `5/5/5/5/5/5`, `150/150 HP`, `60/60 SP`, zero data loss); atomic creation of stats row on `CHAR_CREATE`; server-side validation & HP/SP clamping (`SANITIZE_STATS`); read-only `STATS` sync on `ENTER_WORLD` & `GET_STATS`; explicit rejection (`ERROR UNAUTHORIZED` + `AUTHZ_DENY stat_modify`) of all client stat-modification attempts.
  - **Minimal Debug Stats Panel (`Client/Assets/LocalConnection.cs`, `Client/Assets/PrototypeWorld.cs`)**: Compact read-only in-world debug panel showing character name, class, level, `HP/MaxHp`, `SP/MaxSp`, 6 base stats, and derived `ATK/DEF` (Login & Character Selection UI untouched).
- **Actual Test Evidence**:
  - `Tools/Publish-Server.ps1`: exit 0, **0 errors / 0 warnings** (`Eternal.Shared.dll` SHA-256 `60425BABA2E3BE822DE4AB7617BBFAA80B26713B95E2825747626C2F2948B13B`, `EternalServer.exe` SHA-256 `96BA6CA6862B85C24EBFB58FA1A785E7F8D4FE80AD658322C62B4F253BF9DAD7`).
  - Unity `6000.7.0f1` `FoundationBuild.Windows` (`Builds/phase007a-build.log`): `Succeeded, errors=0, warnings=0`.
  - `python Tests/phase007a.py`: exit 0 — verified all 12 QA checks on isolated mock DBs (`Builds/phase007a-test/`): genuine Phase 006 `v1 → v2` migration with 0 data loss & idempotent restart, new character default villager stats, server-side class/level/stat clamping (`SANITIZE_STATS`), unauthorized client stat-modification rejection in Lobby & InWorld (`ERROR UNAUTHORIZED` + `AUTHZ_DENY stat_modify`), HP/SP upper (`99999 -> 150/60`) & lower (`-42 -> 0`) clamping, `STATS`/`GET_STATS` sync, save/load & server-restart persistence (`Lv 3, HP 180/230, SP 45/70, ATK 31, DEF 14`), multi-character & multi-account isolation, and live compiled `Eternal.exe` `STATS_SYNC` verification (`localSprites=1`, 0 exceptions, `STOP active=0`).
  - Regressions: `Tests/phase006.py` PASS (19/19 gates + Unity E2E), `Tests/phase005.py` PASS (12 checks + live PIDs 39736/41632 + cross-client identity `13->0`, `14->1`), `Tests/phase004.py` PASS (speed `1.0039` u / `0.200911 s`, 40 transfers), `Tests/phase003.py` PASS (5 rejections + 4 sessions, `STOP active=0`).
  - **Mew Code Review Fix**: Added upper-level guard `lv > StatCalculator.MaxLevel` in `StatsProtocol.TryParseStats()` (`Shared/CharacterStats.cs`) and explicit `level = 500 -> 99` boundary clamping test in `Tests/phase007a.py`; rebuilt Server & Unity (`0 errors, 0 warnings`) and re-verified `Tests/phase007a.py` + `Tests/phase006.py` PASS.
- **Known Issues / Scope Notes**:
  - Starter stats and derived stat formulas are strictly provisional prototype values (`PROVISIONAL_TEST_VALUE`) and are not locked as final balance.
  - Interactive manual inspection of the Debug Stats Panel by SAN and code review by Mew / SAN pending before merging PR #4.
- **Next Authorized Action**:
  - Mew and SAN review Draft PR #4 (`feature/007a-character-stats`) and SAN verifies the Debug Stats Panel interactively (`.\Tools\Play-Local.ps1 -Players 1` or `-Players 2`). Stop here; do not begin Phase 007-B until SAN grants explicit approval.

## Phase 007-A final acceptance — PASS, 2026-12-13

- **Date / Time**: 2026-12-13 17:50 +07:00
- **Agent**: Mimi / Antigravity (`Gemini Neon`)
- **Closure & Merge Confirmation**: SAN confirmed manual QA, approved PR #4 merge and Phase 007-B provisional monster test values (`TestMonster_001`). PR #4 (`feature/007a-character-stats`, including Mew code review fix `20895c92` enforcing `MaxLevel` upper bound in `StatsProtocol.TryParseStats`) was merged cleanly into `main` at `6470cb0321e7f464fc9b87f72eb3691853deb46a` and logged in Google Drive `Development Log` Revision 24.

## Phase 007-B — Monster & AI Foundation (Automated QA PASS & SAN Manual QA PASS; PR Review & Merge Pending), 2026-12-13

- **Date / Time**: 2026-12-13 18:03 +07:00
- **Agent**: Mimi / Antigravity (`Gemini Neon`)
- **Current Phase**: Phase 007-B — Monster & AI Foundation
- **Git Branch**: `feature/007b-monster-ai` (branched from approved `main` `6470cb0321e7f464fc9b87f72eb3691853deb46a`)
- **Monster Architecture Decisions (`docs/ADR-001.md`, `docs/ADR-003.md`)**:
  - **Three-Layer Separation**: Static `MonsterDefinition` / `MonsterCatalog` / `MonsterSpawnConfig` / `MonsterSpawnCatalog` in pure `.NET Standard 2.1` (`Shared/Monsters.cs`, zero Unity API), server-authoritative runtime `MonsterInstance` & `MonsterManager` (`Server/Monsters/*`), and transient world-only lifecycle (zero persistence into SQLite character tables).
  - **Disjoint Entity IDs & Typed Wire Contracts**: Monster Entity IDs start at `100001` (`MonsterProtocol.EntityIdBase = 100000`), strictly disjoint from player Entity IDs (`1..99999`). Typed messages (`MSPAWN`, `MUPDATE`, `MDESPAWN`) travel over existing TCP v1 and reconcile atomically inside `SNAP_BEGIN..SNAP_END` without altering Phase 003–007-A player contracts.
  - **Bounded 20 Hz Server FSM AI**: `IDLE`, `WANDER`, and `RETURN` states stepped inside `WorldState` at 20 Hz with bounded per-tick budget (`MaxAiUpdatesPerTick = 64`), deterministic PRNG (`--monster-seed`), finite/map-boundary/gate-avoidance/speed validation, and automatic `RETURN` leash when displaced beyond `WanderRadius`.
  - **Authority Boundary**: Client-sent monster commands (`MSPAWN`, `MUPDATE`, `MDESPAWN`, `MONSTER_*`, `SPAWN_MONSTER`, `DESPAWN_MONSTER`, `MOVE_MONSTER`, `SET_MONSTER_*`) are rejected with `ERROR AUTH` (unauthenticated) or `ERROR UNAUTHORIZED` (authenticated) and audit-logged (`AUTHZ_DENY monster_cmd`).
- **Temporary Prototype Test Values (`PROVISIONAL_TEST_VALUE`, NOT locked final balance)**:
  - Single original prototype monster: `TestMonster_001` (`BaseLevel = 1`, `BaseStats = 4/4/4/2/4/3`, `MaxHP = 120`, `Attack = 12`, `Defense = 4`, `MoveSpeed = 2.2 u/s`, `BehaviorType = PassiveWander`), rendered via original procedural pixel-art sprite (`Client/Assets/MonsterSprite.cs`; zero third-party or RO/TalesWeaver assets).
  - Prototype test map layout (NOT final world layout): `Map_A` safe zone (`0` monsters); `Map_B` test zone with 2 spawn points (`MapB_Spawn_01` at `(1.5, 2.0)` and `MapB_Spawn_02` at `(3.0, -2.0)`, `SpawnRadius = 0.5`, `WanderRadius = 2.8`, `MaximumInstances = 1` each, `RespawnDelay = 5.0 s`).
- **Changed Files**:
  - `Shared/Monsters.cs`
  - `Server/ServerMetrics.cs`, `Server/Monsters/MonsterInstance.cs`, `Server/Monsters/MonsterManager.cs`, `Server/Player.cs`, `Server/WorldState.cs`, `Server/Program.cs`
  - `Client/Assets/MonsterSprite.cs` (+ `.meta`), `Client/Assets/MonsterView.cs` (+ `.meta`), `Client/Assets/LocalConnection.cs`, `Client/Assets/PrototypeWorld.cs`
  - `Tests/phase007b.py`, `docs/ADR-001.md`, `docs/ADR-003.md`, `README.md`, `docs/HANDOFF.md`
- **Actual Test Evidence**:
  - `Tools/Publish-Server.ps1`: exit 0, **0 errors / 0 warnings** (`Eternal.Shared.dll` SHA-256 `11FDEB6F084ACAB53C506132D007AB6B79084ADBFDBF14E5375A0E303327717A`, `EternalServer.exe` SHA-256 `791A81BE63E7E5DAC886A3AE781EA18D74286950C9A1FCDF328CB29AF6CB406C`).
  - Unity `6000.7.0f1` `FoundationBuild.Windows` (`Builds/phase007b-build.log`): `UNITY_BUILD_EXIT=0`, **0 CS errors / 0 CS warnings**; `.meta` files generated and tracked for `MonsterSprite.cs` and `MonsterView.cs`.
  - `python Tests/phase007b.py`: exit 0 — verified all 19 protocol, lifecycle, security, telemetry, and live 2-client Unity checks (`--monster-seed 42 --monster-idle-ms 300 --monster-respawn-ms 800`): definition & disjoint ID validation (`[100001, 100002]`), valid Map_B spawns & `MaximumInstances` cap (`MONSTER_SPAWN_DENIED`), duplicate prevention, `IDLE`/`WANDER` transitions, `RETURN` leash walking `#100001` home from `(-2.8, 3.8)` to `(1.23, 1.92)` while rejecting OOB/gate pushes, bounded speed (`<= 2.2 u/s`), Map_B bounds & strict Map_A isolation (zero monster packets leaked), 2-client mutual monster visibility, late-joining client live snapshot, controlled despawn/respawn lifecycle (`#100001 gen 1 -> #100003 gen 2`, isolated from Map_A), repeated `Map_A <-> Map_B` crossings with zero ghosts/duplicates, unauthorized monster command rejection (`ERROR AUTH` / `ERROR UNAUTHORIZED` + `AUTHZ_DENY monster_cmd`), player movement compatibility, and live 2-client Unity E2E (`umon_a` & `umon_b` both rendered identical `100001:TestMonster_001:1,100002:TestMonster_001:0`, observed smooth AI travel, passed 180° Q/E orbit, cleared back to `monsters=0 monsterSprites=0` in `Map_A`, 0 exceptions).
  - Full Regression Suite (#20): `Tests/phase007a.py` PASS (12/12 + Unity `STATS_SYNC`), `Tests/phase006.py` PASS (19/19 + Unity E2E), `Tests/phase005.py` PASS (12/12 + live PIDs 34548/20460, `13->palette 0, 14->palette 1`), `Tests/phase004.py` PASS (`1.002 u / 0.200521 s`, PIDs 5948/44228, 40 transfers), `Tests/phase003.py` PASS (5 rejections + PIDs 36548/26992, 4 sessions, `STOP active=0`).
  - Secret & Hygiene Scan: `SECRET_HITS=0`; `.git/info/exclude` protecting `/REPO GITHUB & PAT.txt` preserved; zero DB/WAL/SHM/Build/Library/Temp/credential files staged.
- **Performance Baseline (Small-Scale Prototype Observation — NOT a High-Load Claim)**:
  - Active 2-player / 2-monster snapshot (`Builds/phase007b-test/server-protocol.log`): `ticks=260`, `tick_avg_ms=0.2293 ms`, `tick_max_ms=8.1700 ms` (initial cold warmup spike), `monsters=2`, `players=2`, `entities=4`, `cpu_ms=562.50 ms` (`cpu_pct=0.36%`), `net_msgs=846` (`monster_msgs=583`), `max_queue_depth=8 / 512`, `slow_drops=0`.
  - Shutdown summary: `ticks=264`, `tick_avg_ms=0.2457 ms`, `tick_max_ms=8.1700 ms`, `cpu_ms=625.00 ms` (`cpu_pct=0.39%`), `net_msgs=857` (`monster_msgs=592`), `max_queue_depth=8 / 512`, `slow_drops=0`, `STOP active=0`.
- **Known Issues / Scope Notes**:
  - Combat, aggro/chase, damage, player death, EXP, level-up, loot, and inventory are intentionally out of scope for Phase 007-B.
  - All `TestMonster_001` stats and `Map_A` / `Map_B` spawn placements are strictly provisional test values pending future SAN design lock.
- **SAN Manual QA — PASS (2026-12-13 18:14 +07:00)**:
  - SAN interactively tested two live Windows client windows via `.\Tools\Play-Local.ps1 -Players 2` (`EternalServer` PID `27088`, clients PIDs `16448` / `40300`) and verified all 5 checks:
    1. Login to `Map_A`: confirmed safe zone (`Monsters: 0`, zero monsters spawned).
    2. Crossed to `Map_B` on both clients: observed both `TestMonster_001` instances with matching names, IDs, colors, and live AI states.
    3. Cross-client synchronization: confirmed monsters moved smoothly and simultaneously across both windows.
    4. Controls & Camera: confirmed click-to-move and `Q`/`E` 180° camera rotation worked cleanly with directional monster facing and zero input interference.
    5. Returned to `Map_A`: confirmed zero monsters / zero ghosts remained.
- **Draft Pull Request #5 (Open & Verified)**:
  - URL: <https://github.com/goddricg/eternal-mmorpg/pull/5>
  - Title: `Phase 007-B: Monster & AI Foundation (Draft)`
  - Branches: `main` (`6470cb0321e7f464fc9b87f72eb3691853deb46a`) ← `feature/007b-monster-ai`
  - Status: `open`, `draft=true`, `merged=false`
- **Mew Code Review Fix (`Server/Monsters/MonsterInstance.cs`, `Tests/phase007b.py`)**:
  - Removed the `RETURN`-state gate-wedge fallback snap to `SpawnPosition` and replaced it with deterministic tangent detour steering (`TryFindGateDetourCandidate`) around `Map.Gate` while preserving `step <= budget` (`dt * MoveSpeed`) on every tick.
  - Removed `ArrivalEpsilon` movement-budget overshoot snaps in `AdvanceTowardTarget()` and `StepAi()` so every substep strictly satisfies `step <= Math.Min(MaxSubstep, Math.Min(budget, dist))`.
  - Added per-simulation-tick displacement assertions during both `WANDER` (`max_step = 0.1390 u`) and gate-avoiding `RETURN` from `(-6.5, -0.4)` behind `Map_B` gate to `(1.23, 1.76)` (`78` continuous frames, `max_step = 0.1401 u`, zero teleport, zero gate entry).
  - Re-verified `Tools/Publish-Server.ps1` (0 err/0 warn), `Tests/phase007b.py` PASS, `Tests/phase007a.py` PASS, `Tests/phase006.py` PASS, and `Tests/phase005.py` PASS (PIDs `9500`/`1596`).
- **Next Authorized Action**:
  - Mew reviews Draft PR #5 (<https://github.com/goddricg/eternal-mmorpg/pull/5>; Automated QA 20/20 PASS + SAN Manual QA 5/5 PASS) and await explicit SAN approval before merging PR #5 into `main`. Stop at Phase 007-B; do NOT start Phase 007-C (Combat System) until SAN grants explicit approval.

## Phase 007-B final acceptance — PASS, 2026-12-13

- **Date / Time**: 2026-12-13 18:49 +07:00
- **Agent**: Mimi / Antigravity (`Gemini Neon`)
- **Closure & Merge Confirmation**: Fixed all 5 Mew review findings (`0aec23a337b4110cb85f5afbda67936174679a74`), SAN explicitly approved Merge PR #5 and Phase 007-C provisional combat test values, and PR #5 merged cleanly into `main` at `bd2db03a5e605a61f03609fb1491c0381b2e2c96` (recorded in Google Drive `Development Log` Revision 26).

## Phase 007-C — Server-Authoritative Combat System (Automated QA PASS 26/26; SAN Manual QA & PR Review Pending), 2026-12-13

- **Date / Time**: 2026-12-13 19:01 +07:00
- **Agent**: Mimi / Antigravity (`Gemini Neon`)
- **Current Phase**: Phase 007-C — Server-Authoritative Combat System
- **Git Branch**: `feature/007c-combat-system` (branched from approved `main` `bd2db03a5e605a61f03609fb1491c0381b2e2c96`)
- **Combat Architecture (`docs/ADR-001.md`, `docs/ADR-003.md`)**:
  - **Shared Contracts (`Shared/Combat.cs`, `Shared/Map.cs`, `Shared/Monsters.cs`)**: Pure `.NET Standard 2.1` (zero Unity API) `CombatConstants`, `CombatCalculator`, typed TCP v1 combat verbs (`ATTACK`, `CANCEL_ATTACK`, `RESPAWN`) and server events (`CTARGET`, `CDMG`, `CDEATH` with unique `<outcomeId>` for future EXP/Loot, `CHP`, `PRESPAWN`, `COMBAT_ERR`), explicit `Map.IsSafeZone` (`Map_A` safe, `Map_B` combat), and configuration-driven `MonsterBehaviorType.PassiveRetaliatory` + `CHASE`/`ATTACK`/`DEAD` AI states.
  - **Server Authority (`Server/Combat/ICombatActor.cs`, `Server/Combat/CombatEngine.cs`, `Server/Player.cs`, `Server/Monsters/*`, `Server/WorldState.cs`, `Server/Program.cs`)**: Unified `ICombatActor` with atomic single-death `TryApplyDamage` inside `WorldState`'s single lock (eliminating duplicate damage and duplicate death events under simultaneous 2-client kills); 12-point attack validation (auth, ownership, alive, target exists/alive, same map, entity ID & `SpawnGeneration`, melee range + auto-approach, cooldown/spam guard, safe zone, non-PvP, finite coords); retaliatory monster chase/attack/combat-leash return preserving Mew's tangent gate-detour & per-tick budget invariant; client combat spoof commands (`DAMAGE`, `CDMG`, `CDEATH`, `KILL_MONSTER`, `HEAL`, `FORCE_RESPAWN`, etc.) rejected with `ERROR AUTH` / `ERROR UNAUTHORIZED` (`AUTHZ_DENY combat_cmd`).
  - **Atomic Persistence (`Server/Persistence/*`, Schema v2 — no migration needed)**: `SaveCharacterStateAndVitals` & `SaveCharactersAndVitalsBatch` commit `characters` (`map_id, pos_x, pos_z`) and `character_stats` (`current_hp, current_sp`) in a single `BEGIN IMMEDIATE` transaction on death, combat logout, disconnect, autosave, shutdown, and respawn. Dead players (`HP = 0`) remain `DEAD` across logout/reconnect/server restart; `RESPAWN` commits DB state before mutating live world state (returning `ERROR STORAGE` and preserving `DEAD` on write failure).
  - **Unity Combat Presentation (`Client/Assets/LocalConnection.cs`, `MonsterView.cs`, `RemotePlayerView.cs`, `PrototypeWorld.cs`)**: Click-to-target monster picking (ground click cancels target & walks), crimson target selection ring, overhead monster HP bars, floating damage numbers (`-13` / `-3`), server-driven hit flash & attack pulse, `[DEAD]` tint & temporary `"YOU DIED"` Respawn modal, monotonic event-ID duplicate filter, preserving 180° Q/E orbit.
- **Provisional Combat Rules (`PROVISIONAL_TEST_VALUE`, NOT locked final balance)**:
  - Damage formula: `max(1, Attacker.ATK - Target.DEF)` → Starter Villager (`ATK 17, DEF 9, HP 150, SP 60`) vs `TestMonster_001` (`ATK 12, DEF 4, HP 120`) deals `13` (Player→Monster) and `3` (Monster→Player); `ATK <= DEF` deals `1`.
  - Melee Attack Range `1.8 u` (approach stop `1.4 u`), Attack Interval `1.0 s`, `PassiveRetaliatory` behavior with `CombatLeashRadius = 5.5 u`, deterministic first-locked target policy, Respawn at `Map_A (0, 0)` with `100%` HP/SP and zero EXP/item penalty (D6).
- **Changed Files**:
  - `Shared/Map.cs`, `Shared/Monsters.cs`, `Shared/Combat.cs`
  - `Server/Combat/ICombatActor.cs`, `Server/Combat/CombatEngine.cs`, `Server/ServerMetrics.cs`, `Server/Player.cs`, `Server/Monsters/MonsterInstance.cs`, `Server/Monsters/MonsterManager.cs`, `Server/Persistence/Models.cs`, `Server/Persistence/IPersistenceStore.cs`, `Server/Persistence/SqlitePersistenceStore.cs`, `Server/WorldState.cs`, `Server/Program.cs`
  - `Client/Assets/LocalConnection.cs`, `Client/Assets/MonsterView.cs`, `Client/Assets/RemotePlayerView.cs`, `Client/Assets/PrototypeWorld.cs`
  - `Tests/phase007c.py`, `docs/ADR-001.md`, `docs/ADR-003.md`, `README.md`, `docs/HANDOFF.md`
- **Actual Test Evidence**:
  - `Tools/Publish-Server.ps1`: exit 0, **0 errors / 0 warnings** (`Eternal.Shared.dll` SHA-256 `2AC8994B1F6E8953011E171A14D81FF6C118675D4A6EEB03A9D3A426724EEE1C`, `EternalServer.exe` SHA-256 `7CC2BE29E3A2634CD0ECF6F851FC647375F86BBAC3B2CD92DC8E9EB6DF21CB55`).
  - Unity `6000.7.0f1` `FoundationBuild.Windows` (`Builds/phase007c-build.log`): `UNITY_BUILD_EXIT=0`, **0 CS errors / 0 CS warnings**.
  - `python Tests/phase007c.py`: exit 0 — verified all 25 automated combat/persistence/security/Unity checks: valid attack, exact damage `13`/`3`, minimum damage `1` (`ATK 12 vs DEF 54`), out-of-range auto-approach (`<= 1.8u`), `1.04 s` cooldown & 10x spam resistance, unauthorized combat spoof rejection (`ERROR AUTH`/`ERROR UNAUTHORIZED`), safe-zone (`Map_A`) & cross-map isolation, PvP rejection (`COMBAT_ERR PVP_DISABLED`), passive→retaliatory aggro, chase & combat leash return, `CANCEL_ATTACK` & `MOVE` target cancellation, stale generation & dead-target rejection, simultaneous 2-client kill emitting strictly 1 `CDEATH` (`outcome=1`) & 0 post-death damage, clean monster respawn (`#100003`, `gen 2`, `HP 120`, count=2), player death (`HP=0`, dead move/attack blocked), abrupt combat disconnect persisting `HP=147/150` & clearing aggro, dead persistence across logout & server restart, read-only DB write failure safely preserving `DEAD` + `ERROR STORAGE`, atomic `Map_A (0,0)` respawn (`150/150 HP, 60/60 SP`, duplicate respawn blocked), and live 2-client Unity E2E (`ucom_a` & `ucom_b` identical `dmgEvents=13 deathEvents=1 dupEvents=0`, 180° orbit intact, 0 exceptions).
  - Full Regression Suite (#26): `Tests/phase007b.py` PASS (19/19 + gate-avoiding RETURN 79 frames `max_step=0.1413u` + Unity 2-client), `Tests/phase007a.py` PASS (12/12 + Unity), `Tests/phase006.py` PASS (19/19 + Unity), `Tests/phase005.py` PASS (12/12 + PIDs `7956`/`48176`), `Tests/phase004.py` PASS (`1.0027 u / 0.200626 s`, 40 transfers), `Tests/phase003.py` PASS (5 rejections + 4 sessions, `STOP active=0`).
  - Secret & Hygiene Scan: `SECRET_HITS=0`; `.git/info/exclude` intact; zero DB/WAL/SHM/Build/credential files staged.
- **Performance Baseline Comparison (Small-Scale 2-Player / 2-Monster Prototype — NOT a High-Load Claim)**:
  - **Phase 007-B Baseline (Idle/Wander, 2P/2M)**: `ticks=260`, `tick_avg_ms=0.2293 ms`, `tick_max_ms=8.1700 ms`, `cpu_pct=0.36%`, `net_msgs=846` (`monster_msgs=583`), `max_queue_depth=8/512`, `slow_drops=0`.
  - **Phase 007-C Combat Active (2P/2M simultaneous kill burst)**: `ticks=90`, `tick_avg_ms=0.6650 ms`, `tick_max_ms=23.3634 ms` (cold startup/transfer spike over short 90-tick window), `cpu_ms=453.12 ms` (`cpu_pct=0.83%`), `net_msgs=330` (`monster_msgs=169`), `max_queue_depth=10/512`, `slow_drops=0`, `combat_events=13`, `combat_eps=2.87`, `attack_avg_ms=0.0900 ms`, `attack_max_ms=0.4009 ms`, `gc_alloc_kb=554.6 KB`.
- **Known Issues / Scope Notes**:
  - EXP rewards, level-up, loot drops, inventory, skills, PvP, party, and production animations are intentionally excluded from Phase 007-C.
  - Interactive 2-window combat Manual QA by SAN (`.\Tools\Play-Local.ps1 -Players 2`) and code review of Draft PR #6 by Mew / SAN are pending before merge.
- **Next Authorized Action**:
  - SAN tests live 2-client combat (`.\Tools\Play-Local.ps1 -Players 2`), Mew reviews Draft PR #6 (`feature/007c-combat-system`), and await explicit SAN approval before merging PR #6 into `main` or starting Phase 007-D (EXP & Level Progression).

## 007-C review and 007-D handoff — 2026-12-13, 22:35 ICT

SAN confirmed Mimi (Antigravity / Gemini Neon) stopped editing and handed the existing workspace to Mew (Codex / GPT-6.3 Astra) as sole writer. Private PR #6 on feature/007c-combat-system started at 6d8561a76e8d66cfb98c14b442eaf71da4af49d8 against main bd2db03a5e605a61f03609fb1491c0381b2e2c96. Verified Drive records, .NET 10.0.400 win-x64, Unity 6000.7.0f1 and MCP Bootstrap (saved, zero console errors).

Combat review confirmed server checks for target generation, map, range, cooldown and death. A delayed autosave could overwrite death or respawn. Reproduced with SQLite ("Delayed autosave reversed death") and fixed in ea4a6500c32c49184cb1a1e69be18bb80eb9c3dd. Snapshots carry process-local capture order. SQLite advances each character's watermark after commit and skips stale writes. Autosave skips respawns in flight. Schema v2 unchanged. Run dotnet run --project Tests/VitalsOrder to check delayed saves, rollback and retry.

SAN manual QA is incomplete. Two interactive clients started with Tools/Play-Local.ps1 -Players 2 on 47777 using an isolated DB and the pre-fix server. Rebuild via Tools/Publish-Server.ps1 after stopping that session before retesting the fix. Automated checks used the patched server in Builds/review007c/Builds/Server and existing Unity player on 127.0.0.1 port 47778 with isolated DBs and redirected logs. See Builds/review007c/results.txt. Simultaneous kill sample (90 ticks, two clients) averaged 0.3993 ms per tick, max 12.0882 ms, attack average 0.0974 ms, queue peak 10/512, zero slow drops.

SAN approved provisional 007-D rules. TestMonster_001 grants 25 EXP to the killing player, threshold 100 × current level, overflow carries up to level 99. Keep current HP/SP as maxima rise, no stat points or base stat changes. No progression code or migration yet. CombatOutcome IDs restart with the process and cannot alone deduplicate persistent rewards. Require SAN manual acceptance and explicit PR #6 merge approval before 007-D.

All seven suites passed (007-C through 003). Both Unity clients observed one death and zero duplicates. Damage counts were 13 and 11. The second client entered Map_B 455 ms later with the monster already attacking. This run does not prove identical event histories.

## 007-C manual QA — 2026-12-13, 22:47 ICT

SAN reported 7/7 PASS for login and entry, click-to-attack, retaliation and HP updates, monster death and respawn, player death and respawn with full HP, real-time agreement across two clients, and targeting after camera rotation. This supersedes the earlier incomplete playtest. SAN did not separately specify the respawn coordinates.

Mew (Codex / GPT-6.3 Astra) verified that the interactive server (PID 1492) started before the persistence fix. The patched server was covered by automated regression and VitalsOrder separately. PR #6 was open and draft at bca86f47b111da595a1642c20fce27638c579d5d on feature/007c-combat-system. Await explicit SAN merge approval before merging and beginning 007-D.

## 007-C accepted and 007-D implementation checkpoint | 2026-12-13 23:02 ICT

SAN confirmed the handoff from Mimi (Antigravity / Gemini Neon) to Mew (Codex / GPT-6) as sole writer. Used the existing workspace. SAN's 7/7 manual report is recorded at 76c50a83a94489114b59d0e58a5cc64d3fecb77b. After stopping the old test clients and server, rebuilt and verified VitalsOrder, death across logout and restart, failed write, full Map_A respawn and two live Unity clients with one death and zero duplicate events each. These were automated checks of the patched build. SAN approved closure. PR #6 merged to 27bfcd33bea65ce5e66c2ddc62cbe6616316e87c on main. Development Log acceptance read back.

Branch feature/007d-exp-level-progression started at that merge. Implementation and tests at 5c25f24265f6606f2570dd0ff9f66dc7dd1bd9bf. Unity 6000.7.0f1 Windows x64 development build succeeded with zero errors and warnings. Shared stays on .NET Standard 2.1, server on .NET 10 x64, 20 Hz loopback TCP. SAN approved the trial curve in ADR-003. TestMonster_001 gives the killing player 25 towards 100 times current level, carries excess to level 99, retains current HP/SP and grants no points or base stats. ADR-001 describes the private EXP subscription.

SQLite WAL schema 3 adds reward_receipts alongside the existing character_stats. A run GUID plus outcome ID survives in the receipt, with a second unique key per monster life. Identical retry has zero effect. The transaction covers the receipt and progression, while ordered vitals snapshots exclude level and EXP. Disconnect waits for pending rewards before unlock. A crash before commit can lose an outcome. After commit the character balance can be recovered without replaying the notification. The server does not reconstruct missing kills. Three failed persistence attempts or a full reward queue can leave a kill unrewarded. Sustained snapshot queue saturation can still stall the tick through synchronous fallback.

Local evidence under ignored Builds/ includes closure007c.txt, phase007d-build.log, 007d-checked.txt and phase007d-test/tmp19qf1bml. VitalsOrder exercised curve boundaries, overflow, eight duplicate attempts, identity conflicts, ownership, rollback and delayed autosaves. The 007-D loopback suite verified migration on a simulated v2 copy, forged commands, admin and player death exclusions, two attackers, two separate rewards, disconnection, abrupt termination before and after commit, failure recovery and live Unity. Four confirmed UI kills reached level 2 with 0/200 EXP, 114/165 HP and 60/65 SP. Restart returned level 2 and 0/200. The automated Unity check observes repaint and requires a visible window.

A held SQLite writer originally blocked a transfer tick for 6032 ms. A bounded background writer now processes immediate snapshots. In the repeat with the writer held through two transfers and two kills, 72 ticks averaged 0.2693 ms, maximum 3.2017 ms. Peak outbound depth 10/512, reward depth 2/512, zero slow drops. The two rewards took 558.3445 and 177.4080 ms end to end. Store calls including contention took 556.2966 and 177.3200 ms. The separate Unity level-up took 23.6024 ms overall, 23.5277 ms in storage and 0.0019 ms in the calculator. Injected write failure returned ERROR STORAGE after 171.6593 ms with no partial receipt. These are local samples.

At 23:04 ICT all seven regression suites (007-C through 003) exited 0 in Builds/reg007dchecked.txt using copies with matching server and Unity script assembly hashes. Both combat clients saw 12 damage events, one death and zero duplicates. The 007-D suite passed three consecutive times (007d-checked.txt and 007d-repeat1/2.txt). Across the three held-writer samples, 211 ticks, peak tick 4.5401 ms, peak outbound depth 11 and zero slow drops. The 34 ticks tagged REWARD_TICK peaked at 2.9491 ms.

Next authorized step is SAN manual QA on the draft branch using README.md. Do not merge 007-D or begin 007-E without SAN approval.

## 007-D | SAN manual QA and revision | 2026-12-13 23:16 ICT

SAN reported 7/7 PASS on 47cea9b. Level 2 appeared in Status, but SAN did not see the notification or any effect. SAN requested full HP/SP at level-up and proportional EXP for all damage contributors and waived retesting. The client now has a four-second LEVEL UP banner and gold sparkles. Original sessions stayed on their previous binaries and database.

Mew built the Windows Unity side build and published the .NET server. Updated expected results for v4, shared awards and full vitals. No runtime, migration or regression retest for this revision at SAN's request. Previous automated and manual results apply to the previous rules only. Keep PR #7 in draft pending explicit merge authorization. No 007-E work.

## Agent Handoff — Mew (Codex) to Mimi (Antigravity / Gemini Neon) & Phase 007-E Implementation (Automated QA PASS 27/27; SAN Manual QA & PR Review Pending), 2026-12-14

- **Date / Time**: 2026-12-14 00:02 +07:00 (2026-12-13 17:02 UTC)
- **Agent / Model**: Mimi / Antigravity (`Gemini Neon`) — Single Writer on `D:\Eternal MMORPG` (takeover from Mew / Codex after Phase 007-D closure)
- **Current Phase**: Phase 007-E — Item & Loot System
- **Verified Handoff Baseline**:
  - Phase 007-D closed & merged: PR #7 (`merged=true`), `main = origin/main = af60a502aa36d699a5879950b34ea50550045248`, tested head `41dcda1177580afcaf87fc704f59a98873b78023`.
  - Read `Builds\closureD394\HANDOFF-MIMI.md`, `AGENTS.md`, `README.md`, `docs/HANDOFF.md`, `docs/ADR-001.md`, `docs/ADR-003.md`; verified `.NET SDK 10.0.400 (win-x64)`, `uvx 0.13.15`, `Unity 6000.7.0f1`, Google Drive (`goddricg@gmail.com`, Development Log Rev 34), and local `.git/info/exclude` protecting `/REPO GITHUB & PAT.txt` (unopened).
  - Verified stale `EternalServer.exe` PID `35940` (`D:\Eternal MMORPG\Builds\Server\EternalServer.exe`) on `127.0.0.1:47777` and stopped only that verified process before publishing and testing.
- **Git Branch**: `feature/007e-item-loot-system` (branched cleanly from approved `main` `af60a502aa36d699a5879950b34ea50550045248`)
- **Item & Loot Architecture Decisions (`docs/ADR-001.md`, `docs/ADR-003.md`)**:
  - **Static Item & Loot Catalog (`Shared/Items.cs`, `Shared/Monsters.cs`)**: Pure `.NET Standard 2.1` (zero Unity API). Extensible `ItemCategory` (`Material`, `Consumable`, `Weapon`, `Armor`, `Accessory`, `QuestItem`) populated only with provisional test materials `TestMaterial_001` (80% = `8000 bps`, qty `1–3`) and `TestMaterial_002` (25% = `2500 bps`, qty `1`) in `TestMonster_001_Loot` (`IndependentRolls = true`, exact integer basis points `0..10000` so `0` never drops and `10000` always drops).
  - **Server Loot Authority (`Server/Loot/LootResolver.cs`, `Server/Loot/WorldLootManager.cs`, `Server/WorldProgression.cs`, `Server/WorldState.cs`, `Server/Program.cs`)**:
    - Generated strictly on valid server-confirmed monster combat deaths (player deaths & admin despawns yield zero loot).
    - Ownership: Persistent Character ID with highest total Effective Damage (overkill excluded); exact ties broken by first-hit insertion order; decoupled from EXP sharing; disconnect or map change never transfers ownership.
    - Visibility & Lifetime: Strictly owner-only AND same-map (`LSPAWN` / `LDESPAWN` over TCP v1, reconciled inside `SNAP_BEGIN..SNAP_END`); `60` s lifetime (`--loot-lifetime-ms` test override) despawning cleanly as `EXPIRED` without ever turning public. Production uses CSPRNG (`RandomNumberGenerator`); deterministic testing uses server-only `--loot-seed`.
    - Security: All client-originated loot/item/pickup verbs (`LSPAWN`, `LDESPAWN`, `LOOT_*`, `ITEM_*`, `SPAWN_LOOT`, `ROLL_LOOT`, `GRANT_ITEM`, `ADD_ITEM`, `PICKUP`, `PICKUP_LOOT`, `LOOT_PICKUP`) are rejected with `ERROR AUTH` (unauthenticated) or `ERROR UNAUTHORIZED` (authenticated) and audit-logged (`AUTHZ_DENY loot_cmd`).
  - **Persistence & Schema Migration `v4 → v5` (`Server/Persistence/*`)**:
    - Additive transactional migration adds `loot_outcomes` (PK `(run_id, outcome_id)`, UNIQUE `(run_id, entity, generation)`, FK to `reward_receipts`) and `world_loot` (PK `loot_id`, UNIQUE `(run_id, outcome_id, entry_index)`, FK to `loot_outcomes`, immutable `expires_utc`, `state IN ('ACTIVE','EXPIRED')`), preserving 100% of v1–v4 accounts, characters, stats, receipts, and shares.
    - Single SQLite `BEGIN IMMEDIATE` transaction (`CommitKillSettlement`) atomically commits EXP shares, level-up vitals refills, and durable loot outcomes (including `rolled_count = 0` no-drop records). Any failure rolls back both EXP and loot cleanly. Pre-rolled `LootRollPlan` is generated once per kill and reused across retries; duplicate retries read back original persisted loot rows without re-rolling.
    - Startup hydration restores unexpired `ACTIVE` loot preserving original `expires_utc` (never extending lifetime) and marks past-due rows `EXPIRED`. Runtime expirations run non-blocking in the 20 Hz tick and flush `state='EXPIRED'` on a dedicated background channel drained on graceful shutdown.
  - **Unity Ground Loot Presentation (`Client/Assets/LootSprite.cs` + `.meta`, `LootView.cs` + `.meta`, `LocalConnection.cs`, `PrototypeWorld.cs`)**: Original procedural cyan crystal (`TestMaterial_001`) and amber core (`TestMaterial_002`) sprites (zero RO/TalesWeaver assets), zero colliders/local input, billboarded for 180° Q/E orbit, immediate deactivation before `Destroy()` to avoid 1-frame ghosts, ground item name + `xQty` labels, drop/expiry floating feedback, and `--loot-test` automated 2-client harness.
- **Changed Files**:
  - `Shared/Items.cs`, `Shared/Monsters.cs`
  - `Server/Loot/LootResolver.cs`, `Server/Loot/WorldLootManager.cs`, `Server/Persistence/Models.cs`, `Server/Persistence/IPersistenceStore.cs`, `Server/Persistence/SqlitePersistenceStore.cs`, `Server/Persistence/Progression.cs`, `Server/ServerMetrics.cs`, `Server/WorldProgression.cs`, `Server/WorldState.cs`, `Server/Program.cs`
  - `Client/Assets/LootSprite.cs` (+ `.meta`), `Client/Assets/LootView.cs` (+ `.meta`), `Client/Assets/LocalConnection.cs`, `Client/Assets/PrototypeWorld.cs`
  - `Tests/VitalsOrder/VitalsOrder.csproj`, `Tests/VitalsOrder/Program.cs`, `Tests/VitalsOrder/LootChecks.cs`, `Tests/combat_fixture.py`, `Tests/phase007a.py`, `Tests/phase007d.py`, `Tests/phase007e.py`
  - `docs/ADR-001.md`, `docs/ADR-003.md`, `README.md`, `docs/HANDOFF.md`
- **Build & Artifact Verification (Matching Hashes Confirmed)**:
  - `Tools/Publish-Server.ps1`: exit 0, **0 errors / 0 warnings**
    - `Builds/Server/EternalServer.dll`: SHA-256 `E6127C00BAFCC1D296EB02DFFFDD94FB4FFE5995D087E16006D4E58016DB942B`
    - `Builds/Server/Eternal.Shared.dll` == `Client/Assets/Eternal.Shared.dll`: SHA-256 `34B53DD98ECE260D2756C6FBE6C5795B5E1B6E7FAB4442EE4639E461CE51FA44`
  - Unity `6000.7.0f1` `FoundationBuild.Windows` (`Builds/phase007e-build.log`): `Succeeded, errors=0, warnings=0`
    - `Builds/Client/Eternal_Data/Managed/Assembly-CSharp.dll`: SHA-256 `328FB305667415995CF7DA1C531C8B42E6EA794FAC1A70402A39727E497024C6`
- **Actual Automated Test Evidence (27/27 Required QA Gates PASS)**:
  - `dotnet run --project Tests/VitalsOrder`: exit 0 — verified Item/LootTable validation (#1, #2), 0%/100% probability bounds over 1,000 trials (#3), quantity 1–3 & 1 (#4), independent roll outcomes (#5), `N = 10,000` statistical distribution (`TestMaterial_001 = 79.33%`, avg qty `2.01`; `TestMaterial_002 = 25.98%`; joint `20.64%`, only1 `5869`, only2 `534`, no-drop `1533`) (#6), effective-damage ownership & first-hit tie-break unit checks (#10, #11), atomic EXP+Loot rollback on triggers in both directions (#23), retry returning original persisted loot with zero re-roll (#15), no-drop idempotency (#16), restart run-GUID identity & expiration preservation (#17), and v4→v5 migration integrity (#24).
  - `python -B Tests/phase007e.py` (`Builds/phase007e-test/tmp105x_lbh`): exit 0 — verified default `lootLifetimeMs=60000`, unauthorized loot/pickup command rejection across all 3 states (#22), admin despawn zero loot (#9), valid monster kill & owner-only visibility (#7, #19), cross-map isolation (#20), disconnect/reconnect ownership & decreasing remaining lifetime (`59721 → 57636 ms`) (#13), concurrent 2-client kill zero duplicates (#14), live highest effective damage winning over killing blow (`91 vs 29`) (#10), live exact 60-vs-60 first-hit tie-break (#11), live overkill exclusion (`65 eff vs 83 raw / 55 eff`) + offline late-joining owner snapshot (#12, #21), expiration despawn (`LDESPAWN EXPIRED`, DB `state='EXPIRED'`, never public) (#18), server restart hydration preserving exact `expires_utc` + new `run_id` + live storage trigger rollback & recovery (#17, #23), player death zero loot (#8), live v4→v5 migration (#24), EXP + full-vitals Lv 2 (`165/165 HP`) compatibility (#25), and live 2-client Unity rendering (`owner` saw ground loot sprites, passed 180° orbit, despawned to `0/0`; `observer` witnessed deaths with `maxLoot=0 lootSprites=0`; 0 exceptions) (#26).
  - Full Regression Suite (#27): `Tests/phase003.py` PASS, `Tests/phase004.py` PASS, `Tests/phase005.py` PASS, `Tests/phase006.py` PASS, `Tests/phase007a.py` PASS, `Tests/phase007b.py` PASS, `Tests/phase007c.py` PASS, `Tests/phase007d.py` PASS (100% exit 0 against identical tested binaries).
- **Performance Baseline (Local Prototype Sample — NOT a High-Load Claim)**:
  - Active 4-kill Lv 2 loot settlement sample (`Tests/phase007e.py`): `ticks=136`, `tick_avg_ms=0.2385 ms`, `tick_max_ms=10.1249 ms` (well under 50 ms 20 Hz budget), `loot=6`, `loot_res_avg_ms=0.3500 ms`, `loot_res_max_ms=1.3162 ms`, `reward_tx_avg_ms=33.6061 ms`, `reward_tx_max_ms=38.5305 ms` (off WorldState lock), `reward_queue_max=1 / 512`, `max_queue_depth=7 / 512`, `slow_drops=0`, `cpu_pct=0.87%`.
- **Known Issues & Honest Fault Boundaries**:
  - Pre-commit crash boundary (unchanged from Phase 007-D): an ungraceful process termination before SQLite commits `CommitKillSettlement` can lose that uncommitted kill's EXP and loot; once committed, both survive server restart.
  - All drop rates, quantities, and material definitions are strictly `PROVISIONAL_TEST_VALUE`.
  - Pickup into Inventory, Equipment, Trading, Currency, NPC Shop, and Economy remain out of scope until Phase 007-F (awaiting explicit SAN approval).
- **Next Authorized Action**:
  - SAN Manual QA (`.\Tools\Play-Local.ps1 -Players 2`) and Mew Final Review on Draft PR (`feature/007e-item-loot-system`). Do NOT merge PR or start Phase 007-F (Inventory System) without explicit SAN approval.

## Phase 007-E Design Revision — Map-Wide Visibility, 30s Owner Lock & 31–45s Public Window (PASS 27/27; Ready for SAN Final Approval), 2026-12-14

- **Date / Time**: 2026-12-14 00:21 +07:00 (2026-12-13 17:21 UTC)
- **Agent / Model**: Mimi / Antigravity (`Gemini Hydrogen`) — Single Writer on `D:\Eternal MMORPG`
- **SAN Design Revision Implemented (`PROVISIONAL_TEST_VALUE`, superseding 60s owner-only-visibility draft)**:
  1. **Map-Wide Ground Loot Visibility**: Every player in the same map (`Map_B`) receives `LSPAWN` / `LPUBLIC` / `LDESPAWN` and sees **all** dropped ground items (sprite + Item Name + `xQty` + Owner / Lock or Public timer). Cross-map isolation (`Map_A` vs `Map_B`) stays strictly enforced.
  2. **45s Total Ground Lifetime & Two-Stage Pickup Eligibility (`0–30s` / `31–45s`)**:
     - `0–30s` (`DefaultProtectionMs = 30000`, server CLI `--loot-protect-ms`): **Owner Protected** — only the Persistent Character ID with highest Effective Damage (overkill excluded, tie-break: first hit) holds pickup rights (`LootView` displays `[Yours <n>s]` / `[Owner: <Name> <n>s]`).
     - `31–45s` (`protected_until_utc <= utcNow < expires_utc`): Server broadcasts `LPUBLIC` and promotes DB `access_state='PUBLIC'` asynchronously; ground label switches to `[PUBLIC <n>s]` and everyone on the same map gains pickup eligibility for the remaining 15 seconds.
     - `45s` (`DefaultLifetimeMs = 45000`, `--loot-lifetime-ms`): Server broadcasts `LDESPAWN EXPIRED` and marks DB `state='EXPIRED'` asynchronously.
  3. **Scope Preserved**: Client pickup-into-inventory verbs (`PICKUP`, `PICKUP_LOOT`, `GRANT_ITEM`, etc.) remain rejected (`ERROR AUTH` / `ERROR UNAUTHORIZED`) until Phase 007-F.
- **SQLite Additive Migration `v5 → v6` (`Server/Persistence/*`)**:
  - Adds `owner_name`, `protected_until_utc`, and `access_state` (`'PROTECTED'|'PUBLIC'`) to `world_loot` plus `idx_world_loot_active_map` cleanly across v1–v5 databases (0 data loss).
  - Server restart hydration preserves exact `protected_until_utc` and `expires_utc`, auto-promoting past-due protection rows to `PUBLIC` and expiring past-due rows without ever extending lifetimes.
- **Updated Build & Verified SHA-256 Hashes**:
  - `Tools/Publish-Server.ps1`: exit 0, **0 errors / 0 warnings**
    - `Builds/Server/EternalServer.dll`: SHA-256 `C3F91FAAB3ADC446CC8F8DCDEEA0BFEB07ABB03595F9B423D3B96E392D1C23B1`
    - `Builds/Server/Eternal.Shared.dll` == `Client/Assets/Eternal.Shared.dll`: SHA-256 `6C5B7C2881593C3761173817E90F72A83F1C5B40DE2D1C23835051962ABB0C35`
  - Unity `6000.7.0f1` `FoundationBuild.Windows` (`Builds/phase007e-build.log`): `Succeeded, errors=0, warnings=0`
    - `Builds/Client/Eternal_Data/Managed/Assembly-CSharp.dll`: SHA-256 `DB16A73301E6C431D3D1E6045B222B9C720D57DB89C7CA74E4579DE67B985007`
- **Actual Automated Test Evidence (Post-Revision, Identical Binaries)**:
  - `dotnet run --project Tests/VitalsOrder`: exit 0 — verified all reward checks + Item/LootTable (#1–#2), 0%/100% & 30s/45s defaults (#3), qty 1–3 & 1 + independent roll + N=10,000 distribution (#4–#6), `WorldLootManager.CanPickup` across `[0..30s]` owner-only vs `[31..45s]` public vs wrong-map vs `>=45s` expired, atomic rollback (#23), retry no-reroll (#15), no-drop idempotency (#16), restart protection/expiry preservation (#17), and genuine **v4→v6** + **v5→v6** migrations (#24).
  - `python -B Tests/phase007e.py` (`Builds/phase007e-test/tmp7kzsigws`): exit 0 — verified 26/26 live & 2-client Unity gates: default `lootProtectMs=30000 lootLifetimeMs=45000`, unauthorized rejection (#22), admin despawn zero loot (#9), map-wide visibility on `Map_B` (`A & B` both see item + owner `protMs=29971`, `remMs=44971`; `Map_A=0`) (#7, #19), cross-map hide/restore & late peer entry (#20), disconnect/reconnect timer continuity (`29971->27358ms`, `44971->42358ms`) (#13), concurrent 2-client kill (#14), highest effective damage vs killing blow (#10), exact 60-vs-60 first-hit tie-break (#11), overkill exclusion (`65 eff vs 55 eff`) & offline owner snapshot (#12, #21), live two-stage transition `Protected -> LPUBLIC -> LDESPAWN EXPIRED` (#18), restart past-due lock promotion without extending `expires_utc` & live storage rollback/recovery (#17, #23), player death zero loot (#8), live `v4→v6` migration (#24), Lv 2 `165/165 HP` compatibility (#25), and 2-client Unity rendering (`owner` saw protected drop + 180° orbit + `publics=2` + `despawns=2`; `observer` witnessed `LOOT_TEST OBSERVER_SAW_PROTECTED`, `maxLoot=2`, `publics=2`, `despawns=2`, `lootSprites=0`, 0 exceptions) (#26).
  - Full Regression Suite (#27): `Tests/phase007d.py`, `phase007c.py`, `phase007b.py`, `phase007a.py`, `phase006.py`, `phase005.py`, `phase004.py`, `phase003.py` — **ALL PASS (exit 0)**.
  - **Performance Baseline (Post-Revision)**: `ticks=135`, `tick_avg_ms=0.2352 ms`, `tick_max_ms=10.5936 ms`, `loot=6`, `loot_res_avg_ms=0.2843 ms`, `loot_res_max_ms=1.0221 ms`, `reward_tx_avg_ms=9.4356 ms`, `reward_tx_max_ms=20.6742 ms`, `reward_queue_max=1 / 512`, `max_queue_depth=6 / 512`, `slow_drops=0`, `cpu_pct=0.63%`.
- **Next Authorized Action**:
  - Request explicit **SAN Approval** to close **Phase 007-E** and merge Draft PR #8 (`feature/007e-item-loot-system` → `main`), and await Mew Final Review. Do NOT merge PR #8 or begin Phase 007-F (Inventory System) until SAN explicitly approves.

## Phase 007-E Final Acceptance — PASS & MERGED, 2026-12-14

- **Date / Time**: 2026-12-14 00:36 +07:00 (2026-12-13 17:36 UTC)
- **Agent / Model**: Mimi / Antigravity (`Gemini Hydrogen`) — Single Writer on `D:\Eternal MMORPG`
- **Closure Verification**:
  - Synced `Game Design Record` (append-only `Rev 17 → Rev 18`, readback verified `20,587` chars) with SAN's 2026-12-14 revision (`Map-Wide Visibility`, `30s` owner protection, `31–45s` public unlock, `45s` total ground lifetime) explicitly superseding the earlier 60s owner-only draft without deleting prior history.
  - SAN approved Phase 007-E closure & PR #8 merge and approved Phase 007-F Design Gate (`A–F`: `20` configurable slots without weight, stack up to `MaxStackSize = 99` merging partial stacks first, `1.8` units pickup range with auto-approach and Auto-loot OFF, All-or-Nothing capacity rejection, `I` key Grid/Icon/Quantity/Tooltip UI, zero item loss on death).
  - PR #8 (`feature/007e-item-loot-system` → `main`, head `08d5228820c919be85e4e0d5bcee396ffc5d549b`) merged cleanly into `main` at **`910c2bba7a4985798f0dce607756c4847def3935`**; `feature/007f-inventory-pickup` branched directly from `910c2bba`.

## Phase 007-F — Server-Authoritative Inventory & Atomic Item Pickup (Automated QA PASS 29/29 + Full Regressions; SAN Manual QA & PR Review Pending), 2026-12-14

- **Date / Time**: 2026-12-14 01:02 +07:00 (2026-12-13 18:02 UTC)
- **Agent / Model**: Mimi / Antigravity (`Gemini Hydrogen`) — Single Writer on `D:\Eternal MMORPG`
- **Branch & Base Checkpoint**: `feature/007f-inventory-pickup` cleanly branched from verified `main` `910c2bba7a4985798f0dce607756c4847def3935`
- **SAN Design Gate Decisions (`A–F`, `PROVISIONAL_TEST_VALUE`, recorded in Game Design Record `Rev 19`)**:
  - **A. Capacity**: `20` slots per character (`--inventory-slots <1..200>`, no Weight System).
  - **B. Stacking**: Honors `ItemDefinition.MaxStackSize` (`99` for `TestMaterial_001`/`TestMaterial_002`; `1` slot each for non-stackables), merging lowest `slot_index` partial stack first before allocating lowest empty slots.
  - **C. Pickup Interaction**: Server-enforced **`1.8` units** Pickup Range, Auto-loot OFF; clicking out-of-range ground loot auto-approaches and triggers `PICKUP` on arrival.
  - **D. Inventory Full**: Strict All-or-Nothing rejection (`PICKUP_ERR INV_FULL`) — never partially grants or deletes ground loot.
  - **E. Minimal Inventory UI**: `I` key & HUD button toggle (`4×5` IMGUI grid, procedural icons, quantity, `Used/Capacity`, revision, hover tooltip).
  - **F. Death Rule**: **Zero item loss** on Player Death (per ADR-003 D6).
  - **Preserved Phase 007-E Rules**: Map-wide ground loot visibility (`Map_B`), `30s` owner lock, `31–45s` public pickup (`LPUBLIC`), `45s` expiry (`EXPIRED`), disconnect/restart never extends timers.
- **Persistence & Transaction Architecture (`docs/ADR-001.md`, `docs/ADR-003.md`)**:
  - **Schema Migration `v6 → v7` (`Server/Persistence/SqlitePersistenceStore.cs`)**: Rebuilds `world_loot` with `state IN ('ACTIVE', 'EXPIRED', 'CLAIMED')`, adds `character_inventory_meta` (`capacity`, `revision`), `character_inventory` (`PRIMARY KEY(character_id, slot_index)`, `item_instance_id`), and `loot_claims` (`PRIMARY KEY(loot_id)`, `request_id`), backfilling all existing characters to `20` slots (`rev=0`).
  - **Atomic Single-TX `CommitLootClaim` (`Server/Persistence/InventoryPersistence.cs`, `Server/Inventory/InventoryPlanner.cs`, `Server/WorldInventory.cs`)**: Runs in a single SQLite `BEGIN IMMEDIATE` transaction checking character ownership, `loot_claims` idempotent `(loot_id, request_id)` replay vs conflict, `world_loot` state & expiration-before-claim ordering, map/protection checks, and `InventoryPlanner.PlanAdd` All-or-Nothing allocation before atomically updating `world_loot` (`WHERE state = 'ACTIVE'`), inserting/updating `character_inventory`, writing `loot_claims`, and bumping `revision`. Competing pickup tasks serialize per `characterId` + `lootId` off the 20 Hz `WorldState.gate` lock.
- **Changed Files**:
  - `Shared/Inventory.cs`, `Shared/Items.cs`
  - `Server/Inventory/InventoryPlanner.cs`, `Server/Persistence/Models.cs`, `Server/Persistence/IPersistenceStore.cs`, `Server/Persistence/SqlitePersistenceStore.cs`, `Server/Persistence/InventoryPersistence.cs`, `Server/Loot/WorldLootManager.cs`, `Server/ServerMetrics.cs`, `Server/WorldInventory.cs`, `Server/WorldState.cs`, `Server/Program.cs`
  - `Client/Assets/InventoryUI.cs` (+ `.meta`), `Client/Assets/LootView.cs`, `Client/Assets/LocalConnection.cs`, `Client/Assets/PrototypeWorld.cs`
  - `Tests/VitalsOrder/VitalsOrder.csproj`, `Tests/VitalsOrder/Program.cs`, `Tests/VitalsOrder/LootChecks.cs`, `Tests/VitalsOrder/InventoryChecks.cs`, `Tests/combat_fixture.py`, `Tests/phase007a.py`, `Tests/phase007d.py`, `Tests/phase007e.py`, `Tests/phase007f.py`
  - `docs/ADR-001.md`, `docs/ADR-003.md`, `docs/HANDOFF.md`, `README.md`
- **Verified Build Hashes (Identical Tested Binaries)**:
  - `Tools/Publish-Server.ps1`: exit 0, **0 errors / 0 warnings**
    - `Builds/Server/EternalServer.dll`: SHA-256 `a878da3034a7077ceab2f9b0ed174d1a0a38235073b93598ce82faeb0c9569e4`
    - `Builds/Server/Eternal.Shared.dll` == `Client/Assets/Eternal.Shared.dll`: SHA-256 `3bd4ed8e7adc3ecb2c439d9568077fa84103e697dcf93440e7a7f01012fcf81f`
  - Unity `6000.7.0f1` `FoundationBuild.Windows` (`Builds/phase007f-build.log`): `Succeeded, errors=0, warnings=0`
    - `Builds/Client/Eternal_Data/Managed/Assembly-CSharp.dll`: SHA-256 `34a326c7b91367ef049775ef9f6d3db955926b84d76fb7c305b1e4d9ddb7ea56`
- **Actual Automated Test Evidence (Matching All Tested Binaries Above)**:
  - `dotnet run --project Tests/VitalsOrder`: **exit 0** — verified all Reward & Loot checks plus `InventoryChecks`: stack merge (lowest `SlotIndex` partial priority), `MaxStackSize = 99` overflow (#12, #13), generic non-stackable `MaxStackSize == 1` unit + SQLite allocation (#14), All-or-Nothing `INV_FULL` planner + DB `Capacity = 1` check (#15), owner protection / wrong map / unauthorized / expiration-before-claim / idempotent replay / `AlreadyClaimed` / public window (`31–45s`), restart `CLAIMED` non-rehydration (#22), SQLite `BEFORE INSERT ON loot_claims` & `BEFORE UPDATE ON character_inventory_meta` trigger rollback recovery (#20), and genuine `v6 → v7` migration preservation (#1, #2, #3).
  - `python -B Tests/phase007f.py` (`Builds/phase007f-test/tmpcm66aaer`): **exit 0** — verified all live protocol & 2-client Unity E2E checks: `20`-slot default & `v6 → v7` live server migration (#1, #2), unauth/lobby/in-world/malformed/cross-account command rejection (#11, #25, #26), valid owner pickup & `LDESPAWN CLAIMED` 2-client sync (#4, #27), exact `requestId` replay & `ALREADY_CLAIMED` (#17), stack merge (#12), `OUT_OF_RANGE (>1.8u)` (#9), `OWNER_PROTECTED (<30s)` (#5), `LPUBLIC (31–45s)` pickup (#6), `WRONG_MAP` (#8), expired reject (#7), `--inventory-slots 1` All-or-Nothing `INV_FULL` leaving loot `ACTIVE` (#15), concurrent 2-client public race granting strictly 1 winner (#16), expiry-boundary race (#18), abrupt disconnect + reconnect reconciliation (#19, #21), server restart persistence without `CLAIMED` rehydration (#22, #23), same-account char isolation (#24), Lv 2 `165/165` level-up, `PICKUP_ERR DEAD` + zero item loss on Player Death/Respawn (#10, #29), and live 2-client Unity `--inv-test` (`owner`: `pickOk=1 rev=1 slots=1 cap=20 remLoot=0 lootSprites=0` + 180° Q/E orbit; `observer`: `observedDespawn=1 loot=0 sprites=0`; 0 Unity exceptions) (#28).
  - **Full Regression Suite (#30)**: `Tests/phase007e.py`, `phase007d.py`, `phase007c.py`, `phase007b.py`, `phase007a.py`, `phase006.py`, `phase005.py`, `phase004.py`, `phase003.py` — **ALL PASS (exit 0)**.
- **Performance Telemetry (Local Sample vs Phase 007-E Baseline)**:
  - Phase 007-E baseline (`phase007e.py` post-revision): `tick_avg_ms=0.2352 ms`, `tick_max_ms=10.5936 ms`, `reward_tx_avg_ms=9.4356 ms`.
  - Phase 007-F (`phase007f.py` combat+death sample `ticks=594`): `tick_avg_ms=0.0784 ms`, `tick_max_ms=10.8536 ms` (<50 ms 20 Hz budget), `pickup_avg_ms=0.5048 ms` (max `0.6491 ms`), `inv_tx_avg_ms=61.8951 ms` (off `WorldState.gate`), `inv_queue_max=1 / 512`, `slow_drops=0`.
  - Phase 007-F (`phase007f.py` Unity `--inv-test` sample `ticks=302`): `tick_avg_ms=0.1210 ms`, `tick_max_ms=12.4507 ms`, `pickup_avg_ms=0.6823 ms`, `inv_tx_avg_ms=42.6788 ms`, `inv_queue_max=1 / 512`, `slow_drops=0`.
- **Known Issues & Honest Fault Boundaries**:
  - Crash before `CommitLootClaim` SQLite commit leaves ground loot `ACTIVE` (safely retryable once rebooted, within its original `expires_utc`); crash after SQLite commit but before TCP `INVENTORY_DELTA`/`PICKUP_OK` delivery still persists the item cleanly and recovers on next `ENTER_WORLD` or `GET_INVENTORY`.
  - Equipment, Consumable usage, Inventory Drop/Delete, Trading, Currency, NPC Shop, Storage, Crafting, Weight, Auto-loot, Redweir, Academy, Class Selection, and Public Server remain deferred outside Phase 007-F scope.
- **Next Authorized Action**:
  - Await **SAN Manual QA (`.\Tools\Play-Local.ps1 -Players 2`)** and **Mew / ChatGPT Code Review** on Draft PR (`feature/007f-inventory-pickup` → `main`). **Do NOT merge Draft PR or begin Phase 007-QA / Phase 008 without explicit SAN approval.**

## Phase 007-F SAN Manual QA Revision & Final Acceptance Closure (`PR #9`), 2026-12-14

- **Date / Time**: 2026-12-14 01:36 +07:00 (2026-12-13 18:36 UTC)
- **Agent / Model**: Mimi / Antigravity (`Gemini Hydrogen`) — Single Writer on `D:\Eternal MMORPG`
- **SAN Manual QA Feedback & Polish Implemented**:
  1. **Inventory Grid (`I`)**: Confirmed PASS by SAN (`4×5` grid, slot counter, functional toggle).
  2. **Animated Cute Hand Cursor (`Client/Assets/LootCursor.cs` + `.meta`)**: Added procedural 32×32 `RGBA32` pixel-art Open Hand & Grabbing Hand cursors (lazy-initialized inside `Update()` via `EnsureTextures()` so MonoBehaviour construction stays Unity-safe). Hovering ground loot shows Open Hand; clicking/picking animates Grab ↔ Open cleanly (~9.5 Hz) and toggles on player clicks.
  3. **Owner-Protected Alert & Minimal Ground Item Name (`Client/Assets/PrototypeWorld.cs`, `InventoryUI.cs`, `LootView.cs`)**: When a non-owner attempts to pick up protected loot (`OWNER_PROTECTED`), client displays crisp Thai warning **`"ไม่สามารถเก็บไอเท็มได้"`** (rendered cleanly with OS dynamic font fallback `Tahoma` / `Leelawadee UI` / `Segoe UI` across top-center banner, floating text, and Inventory feedback box). Ground loot label displays **only** the item name (`loot.DisplayName`), removing `[Yours ...s]`, `[Owner: ...s]`, quantity, and cooldown clutter.
  4. **Silent `LPUBLIC` Transition**: Removed visible `[PUBLIC ...s]` ground text and `"Public: ..."` floating text while preserving underlying `30s` lock / `31–45s` public pickup / `45s` expiry behavior (`observedLootPublics` still synchronized cleanly from server).
  5. **Death & Relogin Persistence**: Confirmed PASS by SAN (`0` item loss on death/respawn, preserved across logout/relogin).
- **Updated Verified Build Hashes (Identical Tested Binaries)**:
  - `Tools/Publish-Server.ps1`: exit 0 (`0 errors / 0 warnings`)
    - `Builds/Server/EternalServer.dll`: SHA-256 `1051d201b24893dc22e17af81d6760a99d767064732ce02410354d78f824de33`
    - `Builds/Server/Eternal.Shared.dll` == `Client/Assets/Eternal.Shared.dll`: SHA-256 `b47bb08d6ade7b865bffb390c92327c763b9852caae4067d58ed5367dece4a87`
  - Unity `6000.7.0f1` `FoundationBuild.Windows` (`Builds/phase007f-rev2-build.log`): `UNITY_ERRORS=0 UNITY_WARNINGS=0`
    - `Builds/Client/Eternal_Data/Managed/Assembly-CSharp.dll`: SHA-256 `cdb2e1853dd42fc7040108952bd6425d85f3b4918e0517714eb0375f6883915b`
- **Post-Polish Full Verification & Regression Results**:
  - `dotnet run --project Tests/VitalsOrder`: **PASS** (exit `0`)
  - `python -B Tests/phase007f.py` (`Builds/phase007f-test/tmpjm7t5fx8`): **PASS** (exit `0`, all 7 Gates / 29 QA checks + Live 2-client Unity `--inv-test`: `owner pickOk=1 rev=1 slots=1 cap=20`, `observer observedDespawn=1 loot=0 sprites=0`, 0 Unity exceptions)
  - Full Regression Suite: `phase007e.py`, `phase007d.py`, `phase007c.py`, `phase007b.py`, `phase007a.py`, `phase006.py`, `phase005.py`, `phase004.py`, `phase003.py` — **ALL PASS** (exit `0`)
  - Post-Polish Telemetry: `tick_avg_ms = 0.0703 ms` (combat, max `10.7401 ms`) & `0.1696 ms` (Unity `--inv-test`, max `11.9511 ms`), `pickup_avg_ms = 0.4759–0.6774 ms`, `inv_tx_avg_ms = 32.2444–36.2691 ms` (off `WorldState.gate`), `slow_drops = 0`.
- **Closure Authorization**: SAN explicitly verified 5/5 items and approved closing Phase 007-F upon passing retests ("ถ้าผ่าน คือตัดจบ phase นี้ได้เลย แล้วให้แจ้ง เพื่อรออนุมัติ phase ถัดไป").
- **Next Authorized Action**:
  - Phase 007-F closed & merged into `main` via PR #9 (`https://github.com/goddricg/eternal-mmorpg/pull/9`). **STOP and await explicit SAN approval before beginning Phase 007-QA or Phase 008.**

## Phase 007-QA — Integrated Gameplay Loop Validation & Stabilization (Automated QA + 30m Soak + Full Regressions + SAN Manual QA 5/5 PASS; PR #10 Pending Explicit Merge Approval), 2026-12-14

- **Date / Time**: 2026-12-14 12:48 +07:00 (2026-12-14 05:48 UTC)
- **Agent / Model**: Mimi / Antigravity (`Gemini Hydrogen`) — Single Writer on `D:\Eternal MMORPG`
- **Branch & Base Checkpoint**: `feature/007qa-gameplay-integration` from approved `main` **`2bbbd409930a10582c399edd152001bea50f0cfa`**
- **Draft PR #10**: `https://github.com/goddricg/eternal-mmorpg/pull/10` (`Draft`, pending explicit SAN Merge approval)
- **SAN Manual Acceptance (`2026-12-14 12:48 +07:00`)**: **PASS (5/5)** via `.\Tools\Play-Local.ps1 -Players 2` (`EternalServer` PID `33240`, Clients PIDs `2968` & `36724`) — Account/Map isolation, Combat/EXP/Lv 2, Ground Loot/Animated Hand Cursor/Thai non-owner alert, Inventory `I`/Stack/Death `0%` loss, Logout/Relogin persistence all confirmed by SAN.
- **Mew Code Review Findings Fixed (Root-Cause Verified)**:
  - **Finding A (Runtime-missing Loot Authorization)**: Split durable claim replay (`TryReplayLootClaim`, strictly read-only returning `NotFound` for untracked `ACTIVE` DB rows) from `CommitLootClaim`; added DB Euclidean distance (`claimerPosX, claimerPosZ, maxPickupRange` vs `world_loot.pos_x, pos_z`) and alive checks (`claimerIsAlive` + `character_stats.current_hp > 0`) inside `BEGIN IMMEDIATE`.
  - **Finding B (Pickup Expiration vs DB Contention)**: Linearized expiration/protection evaluation inside `CommitLootClaim` via `Func<DateTime>? utcClock` sampled strictly **after** `BeginImmediate(conn)` acquires the exclusive SQLite write lock (eliminating stale pre-lock timestamps).
  - **Finding C (Pending Operation Ordering)**: Unified `WorldInventory.HandleGetInventory` under a single atomic `lock (gate)` awaiting `pendingByCharacter` + `loading`; added `Player.LastEnqueuedInventoryRevision` monotonic guard on server snapshot/delta enqueues and `notice.Revision < inventoryRevision` rejection in `Client/Assets/PrototypeWorld.cs`.
  - **Telemetry Upgrade (`Server/ServerMetrics.cs`)**: Added zero-alloc ring P95/P99 tick percentile calculation (`tick_p95_ms`, `tick_p99_ms`), 50 ms budget overruns (`tick_overruns`), and `WorkingSet64` MB (`mem_mb`).
- **Changed Files**:
  - `Server/Persistence/Models.cs`, `Server/Persistence/IPersistenceStore.cs`, `Server/Persistence/InventoryPersistence.cs`, `Server/Player.cs`, `Server/ServerMetrics.cs`, `Server/WorldInventory.cs`, `Client/Assets/PrototypeWorld.cs`
  - `Tests/VitalsOrder/InventoryChecks.cs`, `Tests/combat_fixture.py`, `Tests/phase007qa.py`, `Tests/phase007_soak.py`
  - `docs/PHASE-007-QA-REPORT.md`, `docs/HANDOFF.md`, `README.md`
- **Matching Build Hashes (Identical Across All Verified Suites)**:
  - `Builds/Server/EternalServer.dll`: `5429d2a55a880bed4f5e707b7effaf808af9513eaf19341caa31b365bf118238`
  - `Builds/Server/Eternal.Shared.dll` == `Client/Assets/Eternal.Shared.dll`: `3a73c9d04b350e6d7f2b90b452e199bdb76cb466297783ba624461ce37ce411d`
  - `Builds/Client/Eternal_Data/Managed/Assembly-CSharp.dll` (`Builds/phase007qa-build.log`, `0 errors / 0 warnings`): `e48f5d94cb4fbc14224414effef07ee7aa7fc38ef68fa5dd0417632709e30c2e`
- **Verification & Telemetry Summary (Full Detail in `docs/PHASE-007-QA-REPORT.md`)**:
  - `dotnet run --project Tests/VitalsOrder`: **PASS** (`0`) — incl. Finding A & B (`280ms` SQLite WAL contention test + exact 30s/45s equality).
  - `python -B Tests/phase007qa.py` (`Builds/phase007qa-test/tmp_lpbqm3p`): **PASS** (`0`) — full continuous non-resetting DB loop (`#1–#18`), live Finding A/B/C, 6/7-client multiplayer sync, security audit, hard crash recovery, `integrity_check = ok`, and live 2-client Unity `--inv-test` (`0` exceptions).
  - `python -B -u Tests/phase007_soak.py --duration 1800 --clients 6` (`Builds/phase007qa-soak/tmp2a76dual`): **PASS (`1,800s / 30m`)** — `ticks=36,114`, `tick_avg=0.0452 ms`, `p95=0.1010 ms`, `p99=0.1560 ms`, `max=10.8907 ms`, `overruns=0`, `mem 68.27 -> 63.73 MB` (`peak 69.25 MB`), `cpu=0.44%`, `net_msgs=1,634,612`, `net_q_max=55`, `reward_q_max=3`, `inv_q_max=7`, `slow_drops=0`, `pickups=3,691`, `inv_items=5,921 == claims=5,921`, `kills=3,200`, `char_exp=80,000 == share_exp=80,000`, `integrity_check=ok`, `foreign_key_check=[]`.
  - **Full Regression Suite**: `phase007f.py`, `phase007e.py`, `phase007d.py`, `phase007c.py`, `phase007b.py`, `phase007a.py`, `phase006.py`, `phase005.py`, `phase004.py`, `phase003.py` — **ALL PASS** (`exit 0`).
- **Next Authorized Action**:
  - Updated `docs/PHASE-007-QA-REPORT.md` and `docs/HANDOFF.md` with SAN Manual Acceptance `5/5 PASS`; PR #10 approved & merged (see Final Acceptance entry below).

## Phase 007-QA Final Acceptance & Stable Core Gameplay Baseline — CLOSED / MERGED, 2026-12-14

- **Date / Time**: 2026-12-14 12:54 +07:00 (2026-12-14 05:54 UTC)
- **Final Acceptance Authority**: SAN (Pakawin Sandee) — *APPROVED UPON SUBMISSION* | **Architect / Final Review**: Mew / ChatGPT | **Developer**: Mimi / Antigravity (`Gemini Hydrogen`)
- **Merged PR #10 (`Ready for review` -> `Merged`)**: [https://github.com/goddricg/eternal-mmorpg/pull/10](https://github.com/goddricg/eternal-mmorpg/pull/10) (`feature/007qa-gameplay-integration` @ `af667fe215db2896b225a78d3935628fdeefd2c3` -> `main`)
- **Stable Core Gameplay Baseline SHA (`main` Merge Commit)**: **`1754de0730cfe7e8743051554fb7efa05a3de262`** (short: `1754de0`; zero source changes after verified build `f71270e8`)
- **Verified Acceptance Checklist (All Gates Green, `0` Unresolved P0/P1)**:
  - **Automated Integration QA** (`Tests/VitalsOrder` + `Tests/phase007qa.py`): **PASS**
  - **Full Regression Suite** (`phase003.py`–`phase007f.py`, 10/10): **PASS (10/10)**
  - **30-Minute Endurance Soak** (`Tests/phase007_soak.py --duration 1800 --clients 6`, `tmp2a76dual`): **PASS** (`36,114` ticks, `avg=0.0452 ms`, `p95=0.1010 ms`, `p99=0.1560 ms`, `overruns=0`, `mem 68.27->63.73 MB`, `inv_items=5,921 == claims=5,921`, `char_exp=80,000 == share_exp=80,000`)
  - **Database Integrity** (`PRAGMA integrity_check=ok`, `PRAGMA foreign_key_check=[]`, 0 dupes): **PASS**
  - **SAN Manual QA (`.\Tools\Play-Local.ps1 -Players 2`)**: **PASS (5/5)**
- **Preserved Side Branch (`Phase 008 Art Spec Only`)**: `docs/phase008-art-pipeline` == `origin/docs/phase008-art-pipeline` @ `eb5a005e90e644f6e372c498badbe1d510b5d601` (preserved untouched outside `main`)
- **Workspace Status & Next Gate — STOP**:
  - **Phase 007-QA: CLOSED.** Stop editing workspace upon syncing `Development Log` and `Development Roadmap`.
  - **Phase 008: NOT STARTED.** Do NOT begin Phase 008 implementation until SAN explicitly approves Scope `008-A` and passes the Customization & Design Approval Gate with Mew / ChatGPT.

## Phase 008-A • 14 Dec 2026, 13:24 ICT • Awaiting visual review

Mimi / Antigravity (Gemini Hydrogen) → Mew / Codex (GPT-6). SAN authorized the new slice after 007-QA, approved the generated town plan and requested a minimap matching the playable area. The map reads the same half-unit grid as the server. Project Drive contains Redweir-TopView-v1.png and the 15 captures under “008-A Visual QA 7bda8df”.

- Branch feature/008a-redweir-market-slice from main 70d0821. Runtime source 7bda8df. [Draft PR #11](https://github.com/goddricg/eternal-mmorpg/pull/11) is public per SAN's latest approval. No push to main.
- [Launch and tuning](PHASE-008A-MARKET.md) • [Windows evidence, hashes and caveats](QA-008A.md). Run Tools/Play-Market.ps1 from PowerShell to launch the standalone preview without an account, and close the client to stop its dedicated local server.
- PASS • 11 baseline scripts plus VitalsOrder, grid movement and 13 Windows viewpoints. Review the two Bootstrap and thirteen market captures alongside the interactive scene.
- STOP • SAN and Mew / ChatGPT must review scale, walking, camera, occlusion, palette, water and lighting before merge. No 008-B, full city or equipment work.

### 008-A review revision • 14 Dec 2026, 13:53 ICT

SAN accepted the scale of the houses, shop, street and Adventure, lighting, shadows, minimap alignment and readability behind buildings. Preserve these decisions. Architectural variation, local decoration and expanded city mapping remain future work. No new playable district was added.

Runtime a89a077 responds to the requested right-button orbit, muted palette, more natural tree and river and intermittent stops during movement. Use Tools/Play-Market-Review.cmd for the side build (47812) or rebuild Market normally for the updated default client. The first market build at 47808 may still be open and still uses Q/E. No Bootstrap or gameplay server changes in this revision. Hold for SAN to review the revised visuals and movement before any merge or 008-B.

### 008-A • Ground feedback and zoom • 14 Dec 2026 ICT

Review build source 6da9d21 supersedes a89a077. Use Tools/Play-Market-Review.cmd. Left-click walkable ground to pulse the selected position. Right-drag still orbits. Scroll in to IN 150% or out to OUT 180% view width, then press the wheel for 100%. The river and bank backdrop extends beyond the playable grid for wide shots. SAN review remains pending on draft PR 11.

### 008-A • SAN manual and visual QA passed • 14 Dec 2026 ICT

SAN accepted the revised Redweir market preview, including ground-click feedback, wheel zoom and reset. This closes the pending SAN playtest above. The reviewed runtime is 6da9d21. See docs/QA-008A.md for scope and evidence. Keep [PR #11](https://github.com/goddricg/eternal-mmorpg/pull/11) in draft for final review with SAN and Mew / ChatGPT. Hold merge and 008-B until explicitly approved.

### 008-A final handoff, 14 December 2026 ICT

SAN accepted the Windows Market-Review visuals and controls. SAN also confirmed the Mew / ChatGPT review and authorized closure on passing the final checks. The approved visual and technical baseline is the tree merged by [PR #11](https://github.com/goddricg/eternal-mmorpg/pull/11) into main. The tested source is 325304785a07175b77b263249a584f2857154bab. The closure commit changes only this handoff, the [Phase 008 specification](PHASE-008-ART-MAP-PIPELINE.md) and the [QA evidence](QA-008A.md). The Development Log records the verified merge SHA.

Preserve Redweir's one-street scale, original Adventure sprite, palette, lighting, obstruction fade, 180° right-drag camera, left-click gold ground pulse, wheel zoom and reset, north-up minimap and server-authoritative walkability. See §6 of the specification for the mouse standard. The earlier Q/E rule remains historical for the market. Use the existing isolated [market launcher](PHASE-008A-MARKET.md) for review. Keep Bootstrap gameplay and saved accounts separate.

Blender 5.3.1 background export and import passed. Unity MCP runtime, VRAM usage and batch counts remain unverified. Retain the Windows player evidence for comparisons. Stop here. 008-B requires SAN's Customization & Design Approval Gate for Character Sprite, Animation and Layered Paperdoll.

## 008-B Adventure_Male_001, 14 December 2026 ICT

SAN accepted 008-B1 with the [approval addendum](008B1-APPROVAL-ADDENDUM.md) and authorized the public runtime subset. Work continues only on feature/008b-adventure-male-runtime from f181706. The [Windows review report](QA-008B.md) covers source 486c68a, build hashes, test coverage and limitations. Keep the PR in draft for SAN and Mew. Do not merge or begin another phase.

- Use the isolated Builds/008b/final review folder on the development machine. Play-Adventure-1.cmd launches a local preview server plus one client. Close the preview before using Play-Adventure-2.cmd for a pair. Both use the original market launcher and separate temporary databases.
- Inspect the authenticated gameplay client separately from the Redweir preview. Both clients load the same 128 px master. They retain movement and server-derived direction. The market uses the existing 008-A mouse controls. F8 arms South neutral inspection for the local character. Face the camera at rest to see the five visible layers with two empty equipment slots. Press F8 again to return to breathing Idle.
- Keep the original archive and large source art in the art studio. Only five source rows are shipped. Preserve the approved single flip on SE/E/NE and the precomposed animation fallback. No animated directional layer sprites, equipment artwork or 3D assets were added.
- Outstanding acceptance covers face, scale, foot contact, flicker, the neutral composition and approved asymmetry trade-off. Full animated Paperdoll remains unverified.

## 008-B follow-up after SAN's nine checks

Use the local **Builds/008b-fix/Compare-Adventure.html** to inspect the paired SW and SE captures and the front at 100% and IN 150%. Launch **Builds/008b-fix/Play-Adventure-1.cmd** for an interactive check or close it before using Play-Adventure-2.cmd. The older 008b/final folder remains the original review build.

Review source 6ee5489 and [updated evidence](QA-008B.md). In the new build F8 returns to a stationary pose. The four-frame Idle is reserved for recent combat events. Both lower diagonals use the resting head in the six imported walking textures. Keep the original assets intact. Confirm only the revised behavior with SAN, especially the join at the scarf and readability during movement. There is no new feature approval or permission to merge.

## 008-B2B · v2.0 Windows review

Use [the B2B report](QA-008B2B.md) and the local folder `Builds/008b2b`. Open Review-008B2.html to compare the captures or use Play-Adventure-1.cmd and Play-Adventure-2.cmd one at a time. The review default is 512 Bilinear. F6, F7 and F9 select the 128, 256 and 512 tiers. F10 changes the filter. F8 switches the South neutral stack. Review the face at normal and IN 150%, the two diagonal starts and stops at OUT 140%, and the 128 one-pixel tolerance before locking the art standard.

The current client requires the v2 baked flag. Keep the v1 pixel correction removed. Use Tools/Import-AdventureV2.py for the pinned package and keep Studio source files and local captures outside version control. The three indices are mapped to Runtime.json in each tier. Current scope ends at SAN runtime review. Keep PR #12 in draft and reserve the public release of the new tiers for SAN.

## 008-B2B · SAN accepted, synced for Mew / ChatGPT final review · 14 December 2026 ICT

SAN confirmed F8 after the correction and approved all 10 manual and visual checks. The [QA report](QA-008B2B.md) records that decision under SAN manual review. Earlier requests for keyboard and visual review describe the original benchmark. SAN subsequently authorized the four local commits on the public feature branch. [PR #12](https://github.com/goddricg/eternal-mmorpg/pull/12) stays in draft for final review. Stop here before merge or Phase 009.

- Fast-forwarded `feature/008b-adventure-male-runtime` from `95a74c43a4596258f22b445c49bf11e0ca4938e3` through `d7a0686`, `41d663b`, `00366f1` and `da3b4a8`. Verified the remote branch, PR head and both documentation blobs. The base remains `f181706e8648eca8312de3af7c7151088dc8d68b`.
- Rebuilt from synced commit `da3b4a8a8ccf71e1d86c4ad875eeaf4551d78075` in `Builds/sync8b-da3b4a8`. Verified the pinned archive (464 entries), 171 runtime PNGs and four JSON files. Server publish and both Windows development builds exited 0. Unity 6000.7.0f1 reported 0 errors and 0 warnings for each build. Editor startup also logged a licensing refresh error and the initial import reported UAL0010 and UAL0013 static cleanup warnings. The rebuilt Assembly-CSharp.dll SHA-256 is `EA7DD715F818864525195CF2B10DFB3B68E88732D9AADC9FEF8282902D372F89` for both players.
- All 11 regression suites from 003 through 007-QA, VitalsOrder, grid, market visual, tier and two-player checks, and F8 passed. The existing preview occupied 47808. The disposable grid copy used 47813 with identical assertions. The visual route used the review launcher settings on 47812. F8 passed 18/18 pairs and full RGBA equality for each tier. The 512 Bilinear character crops also matched the SAN review captures at all three zoom settings.
- Six-client soak for 300 seconds passed with 6,096 ticks, 24.7082 ms worst tick, zero overruns and zero slow drops. Inventory and claims both totaled 945. Character and distributed EXP both totaled 13,350. All 47 isolated SQLite files passed integrity and foreign key checks. See local `results.txt`, `integrity.txt`, `artifacts.sha256`, `visual-continuity.txt` and individual logs in the rebuild folder.
- F8 approval covers Adventure_Male_001 v2 in the stock South neutral pose with five visible layers and empty slots 06–07. Other directions, walk and combat idle use baked frames. Full animated Paperdoll, replacement outfits and first-use latency remain unverified. The approval does not establish a universal art standard.
