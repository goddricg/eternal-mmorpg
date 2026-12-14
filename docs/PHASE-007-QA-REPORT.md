# Phase 007-QA — Integrated Gameplay Loop Validation & Stabilization Report

- **Date / Time**: 2026-12-14 12:48 +07:00 (2026-12-14 05:48 UTC)
- **Developer Agent / Model**: Mimi / Antigravity (`Gemini Hydrogen`) — Single Writer on `D:\Eternal MMORPG`
- **Architect & Reviewer**: Mew / ChatGPT
- **Owner / Approver**: SAN (Pakawin Sandee)
- **Approved Starting `main`**: `2bbbd409930a10582c399edd152001bea50f0cfa` (PR #9 Merged)
- **Feature Branch**: `feature/007qa-gameplay-integration`

---

## 1. Verified Build & Binary Provenance (100% Identical Across All Runs)

| Artifact | Result / Status | Full SHA-256 Hash |
| :--- | :--- | :--- |
| `Builds/Server/EternalServer.dll` (`Publish-Server.ps1`) | **PASS** (`0 errors / 0 warnings`) | `5429d2a55a880bed4f5e707b7effaf808af9513eaf19341caa31b365bf118238` |
| `Builds/Server/Eternal.Shared.dll` == `Client/Assets/Eternal.Shared.dll` | **PASS / MATCH 100%** | `3a73c9d04b350e6d7f2b90b452e199bdb76cb466297783ba624461ce37ce411d` |
| `Builds/Client/Eternal_Data/Managed/Assembly-CSharp.dll` (`FoundationBuild.Windows`) | **PASS** (`0 errors / 0 warnings`, [phase007qa-build.log](file:///d:/Eternal%20MMORPG/Builds/phase007qa-build.log)) | `e48f5d94cb4fbc14224414effef07ee7aa7fc38ef68fa5dd0417632709e30c2e` |

---

## 2. Mew Code Review Findings (Root Cause Analysis & Verified Fixes)

| Finding | Priority | Root Cause Identified | Fix Implemented | Verification |
| :--- | :--- | :--- | :--- | :--- |
| **A. Runtime-missing Loot Authorization** | **P0** (Fixed) | `WorldInventory.HandlePickupLoot` routed `worldLoot.TryGetActive(...) == false` straight to `CommitLootClaim`, while `CommitLootClaim` did not verify DB Euclidean distance (`pos_x, pos_z`) or DB `current_hp > 0`. An untracked `ACTIVE` DB row could bypass distance/runtime validation. | Split durable replay into read-only `IPersistenceStore.TryReplayLootClaim` (explicitly returning `NotFound` for untracked `ACTIVE` rows without claiming). Also added `claimerPosX, claimerPosZ, maxPickupRange` (`OutOfRange`) and `claimerIsAlive` + `character_stats.current_hp > 0` (`Dead`) inside `CommitLootClaim`'s SQLite `BEGIN IMMEDIATE` transaction (`Models.cs`, `IPersistenceStore.cs`, `InventoryPersistence.cs`, `WorldInventory.cs`). | **PASS** (`InventoryChecks.CheckFindingA_RuntimeMissingAndDbAuth` & live `phase007qa.py` Gate 1 Finding A check) |
| **B. Pickup Expiration vs DB Contention** | **P1** (Fixed) | `WorldInventory.HandlePickupLoot` captured `DateTime.UtcNow` *before* acquiring `dbLock` / SQLite `BEGIN IMMEDIATE`. Under SQLite writer contention crossing the 30s or 45s boundary, a stale pre-lock timestamp could claim an expired drop. | Replaced raw `utcNow` with `Func<DateTime>? utcClock` evaluated **strictly AFTER `BeginImmediate(conn)` acquires the exclusive SQLite write lock** (exact linearization point for expiration `expiresUtc <= nowUtc` and public unlock `protectedUntilUtc <= nowUtc`). | **PASS** (`InventoryChecks.CheckFindingB_DbContentionLinearization` 280ms held WAL lock + exact 30s/45s equality + `phase007qa.py` Gate 2 900ms live contention) |
| **C. Pending Operation Ordering** | **P1** (Fixed) | `WorldInventory.HandleGetInventory` released `WorldState.gate` between reading `pendingByCharacter` and assigning `job` (and omitted `loading`); lacked server/client stale-revision guards for out-of-order snapshots vs deltas. | Consolidated `HandleGetInventory` into ONE atomic `lock (gate)` chain awaiting `pendingByCharacter` + `loading`; added monotonic `Player.LastEnqueuedInventoryRevision` in `Server/Player.cs` + `WorldInventory.cs`; added `notice.Revision < inventoryRevision` rejection in `Client/Assets/PrototypeWorld.cs`. | **PASS** (`phase007qa.py` Finding C burst test + `phase007_soak.py` 36,114 ticks `inv_rev_monotonic=True`) |

- **Telemetry Upgrade (`Server/ServerMetrics.cs`)**: Added fixed-ring `8192`-sample P95/P99 tick percentile computation (`tick_p95_ms`, `tick_p99_ms`), 50 ms budget overrun counter (`tick_overruns`), and `WorkingSet64` memory telemetry (`mem_mb`) with zero per-tick allocations.

---

## 3. Master QA Test Matrix

| Suite / Scope | Verdict | Notes / Evidence |
| :--- | :--- | :--- |
| `dotnet run --project Tests/VitalsOrder` | **PASS** (exit `0`) | Rewards, Loot (`N=10,000`), Planner, Finding A & B (`280ms` held WAL lock), SQLite trigger rollbacks, restart `CLAIMED` isolation, `v6→v7` migration. |
| `python -B Tests/phase007qa.py` (Port `47781`) | **PASS** (exit `0`) | Continuous non-resetting DB loop (`#1–#18` + `Finding A/B/C` + `INV_FULL` + Hard Crash + 6/7-client multiplayer + Security + Live 2-client Unity `--inv-test`). |
| `python -B -u Tests/phase007_soak.py --duration 1800 --clients 6` (Port `47782`) | **PASS (30m / 1,800s)** | Continuous `1,800s` (`36,114` ticks, 6 concurrent active clients, `0` overruns, `0` slow drops, `5,921 == 5,921` items/claims, `3,200` kills, `80,000 == 80,000` char/share EXP, `integrity_check=ok`, `foreign_key_check=[]`). |
| Full Regression: `phase007f.py` .. `phase003.py` | **ALL PASS** (exit `0`) | All 10 scripts (`007-F`, `007-E`, `007-D`, `007-C`, `007-B`, `007-A`, `006`, `005`, `004`, `003`) passed on identical binaries. |
| SAN Manual Interactive Acceptance on `007-QA` Build | **PASS (5/5)** | Confirmed by SAN on `2026-12-14 12:48 +07:00` via `.\Tools\Play-Local.ps1 -Players 2` (`EternalServer` PID `33240`, Clients PIDs `2968` & `36724`): Account/Map isolation, Combat/EXP/Lv2, Loot/Animated Hand Cursor/Thai non-owner warning/minimal labels, Inventory `I`/Stack/Death 0-loss, Logout/Relogin persistence all PASS. Awaiting explicit Merge approval on [PR #10](https://github.com/goddricg/eternal-mmorpg/pull/10). |

---

## 4. Database Integrity & Invariants Audit

Verified cleanly after `Tests/VitalsOrder`, `Tests/phase007qa.py` (`qa_continuous.db`, `find_b_live.db`, `sec_full_crash.db`), and 30-minute `Tests/phase007_soak.py` (`tmp2a76dual\soak.db`):
- `PRAGMA integrity_check` = **`ok`** (`100%` of databases, including after simulated hard crash `proc.kill()`)
- `PRAGMA foreign_key_check` = **`[]`** (`0` orphaned rows)
- `character_inventory WHERE quantity <= 0 OR quantity > 99` = **`0` rows**
- `character_inventory` slot bounds `slot_index < 0 OR slot_index >= capacity` = **`0` rows**
- `loot_claims` vs `world_loot` (`state = 'CLAIMED'`) mismatch = **`0` rows** (`3,354` claims totaling **`5,921`** inventory units == **`5,921`** claimed units after 30m soak; remaining `2` `ACTIVE` rows = `3` units, `1` `EXPIRED` row = `1` unit)
- **Zero EXP & Receipt Duplication**: `3,200` unique kills in `reward_receipts` (`0` duplicate `(run_id, entity, generation)`), `11,882` participant rows in `reward_shares` (`0` duplicate `(run_id, outcome_id, character_id)`), summing to **`80,000`** EXP == **`80,000`** cumulative `character_stats` EXP (6 characters Lv 15–18), and `3,200` unique `loot_outcomes` rows (`0` duplicates).

---

## 5. Stability, Soak & Performance Telemetry (`1,800s / 30 Minutes`, 6 Concurrent Clients)

Log source: [soak_server.log](file:///d:/Eternal%20MMORPG/Builds/phase007qa-soak/tmp2a76dual/soak_server.log) | DB: `Builds/phase007qa-soak/tmp2a76dual/soak.db` (`6,012,928` bytes)

| Metric | `t = 15s` | `t = 915s (15m)` | `t = 1,785s` | Final (`1,800s` Shutdown) | Target / Budget |
| :--- | :---: | :---: | :---: | :---: | :--- |
| **Total Simulation Ticks** | `410` | `18,416` | `35,821` | **`36,114`** | 20 Hz |
| **Tick Avg (ms)** | `0.1301` | `0.0462` | `0.0453` | **`0.0452`** | `<< 50 ms` |
| **Tick P95 / P99 (ms)** | `0.2725` / `1.9665` | `0.1023` / `0.1772` | `0.1017` / `0.1645` | **`0.1010` / `0.1560`** | `<< 50 ms` |
| **Tick Max / Overruns (>50 ms)** | `10.8907` / `0` | `10.8907` / `0` | `10.8907` / `0` | **`10.8907` / `0`** | **`0` overruns** |
| **Memory Working Set (MB)** | `68.27` | `59.94` | `60.00` | **`63.73`** (`peak 69.25`) | Flat plateau (no leak) |
| **CPU Utilization (%)** | — | — | — | **`0.44%`** (`94,750 ms`) | Low overhead |
| **Outbound Net / Combat Events** | — | — | — | **`1,634,612` msgs / `39,828` (`22.05/s`)** | `0` slow drops (`net_q_max 55/512`) |
| **Reward Writer TX / Queue** | — | — | — | **`3,200` kills / `avg 34.1921 ms` (`max 402.5932 ms`)** | `reward_q_max 3/512` |
| **Pickups / Inv TX / Queue** | `26` pickups | `1,912` pickups | `3,665` pickups | **`3,691` pickups (`0.0291 ms`) / `inv_tx avg 32.7709 ms` (`max 639.5066 ms`)** | `inv_q_max 7/512` (off `gate`) |
| **Item & EXP Conservation** | — | — | — | **`5,921 == 5,921` items \| `80,000 == 80,000` EXP** | **`0` duplicates / `0` loss** |

---

## 6. Bug Triage & Known Limitations

- **Unresolved P0 Bugs**: **0**
- **Unresolved P1 Bugs**: **0**
- **P2 / P3 & Honest Architectural Limitations (Unchanged per Scope)**:
  1. **Pre-Commit Crash Window**: An ungraceful server crash *before* `CommitKillSettlement` SQLite commit can lose that single uncommitted kill's EXP/loot; a crash *before* `CommitLootClaim` leaves the ground item `ACTIVE` (retryable inside its original lifetime). Once committed, state survives hard crashes (`integrity_check = ok`).
  2. **30-Minute Endurance Soak Coverage**: Full `1,800s` (`30m 00s`, `36,114` ticks, `6` concurrent active clients) executed cleanly on isolated SQLite WAL with `0` tick overruns, flat memory (`68.27 -> 63.73 MB`), bounded queues (`net_q_max=55`, `reward_q_max=3`, `inv_q_max=7`), `0` slow drops, and `0` Item/EXP duplication (`5,921 == 5,921` items, `80,000 == 80,000` EXP).
  3. **Provisional Content**: `TestMonster_001`, `TestMaterial_001`/`002`, stats, drop rates, `20` inventory slots, `1.8u` pickup range, and `Map_A`/`Map_B` remain `PROVISIONAL_TEST_VALUE`.

---

## 7. SAN Manual QA Record & PR #10 Closure Gate

Executed live via `.\Tools\Play-Local.ps1 -Players 2` (`EternalServer` PID `33240`, `Eternal` PIDs `2968` & `36724`, `2026-12-14 12:48 +07:00`):
1. **Manual Acceptance — PASS (5/5 by SAN)**:
   - Item 1 (Account, Character, `Map_A` safe zone, `Map_B` multiplayer sync, Click-to-Move, Q/E 180°): **PASS**
   - Item 2 (Combat, shared EXP, Lv 2 `165/165 HP`, `65/65 SP`): **PASS**
   - Item 3 (Ground Loot item-name label, Animated Hand Cursor, Thai `"ไม่สามารถเก็บไอเท็มได้"`, 30s/45s lifecycle): **PASS**
   - Item 4 (Inventory `I`, stack merge, auto-approach `1.8u`, Q/E camera, Death/Respawn `0%` item loss): **PASS**
   - Item 5 (Logout/Relogin persistence, no reclaimed loot respawn): **PASS**
2. **PR #10 Merge & Phase 008 Gate**: [PR #10](https://github.com/goddricg/eternal-mmorpg/pull/10) (`feature/007qa-gameplay-integration` → `main`) awaits **explicit SAN Merge approval**. Core Gameplay Baseline is verified (`0` P0/P1 findings, full regressions + 30m soak + SAN 5/5 Manual QA green); **STOP after Phase 007-QA Final Acceptance** until passing the Customization & Design Approval Gate for Phase 008.
