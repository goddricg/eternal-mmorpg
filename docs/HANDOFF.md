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