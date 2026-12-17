# Asset Factory · Phase 008-D

Use a single SQLite ledger per city. Keep the live DB, downloaded images and GLBs outside Git. On this workstation the live DB is `D:/EternalAssetFactory/Redweir/registry.sqlite`. Preserve it across build cleanup. Queue.csv is a read-only export. A missing DB requires reconciliation with Studio before any submission.

## Intake

Run from the repo root with Python 3.11 and Pillow. Another city can provide factory.json under its source directory with the same rule structure as Redweir.json. First matching batch rule wins.

```powershell
python -B Tools/AssetFactory/registry.py "H:/My Drive/Eternal/Eternal MMORPG/Design/Redweir" D:/EternalAssetFactory/Redweir D:/Mimi-Redweir/Drops
python -B Tools/AssetFactory/test_ledger.py D:/EternalAssetFactory/Redweir/registry.sqlite
```

The scan validates counts, caches bytes by SHA-256 and checks horizontal image hashes at Hamming distance ≤6. Similarity and local filename matches are review hints. The ledger stores the generation request separately from design placement. The combined hash of source and settings identifies work. Changes to an existing ID require review. Locked is the default for every site.

## Production gates

Use cloud.open_live() and Worker with Studio(transport, transport.tools, approved_hosts). studio_transport.Transport() uses Codex OAuth and defaults to read only. Only enable dispatch after verification. Bind verified account and task receipt callbacks. Missing receipts pause settlement. Keep all batch jobs on hold. Only after SAN approval, let Worker call ledger.reserve with the approved job hash and cumulative ceiling, provider quote and verified capacity. Mark submitted with the returned task ID. For an interrupted DISPATCHING state reconcile in Studio first. Never send again on network timeout. Poll RUNNING by task ID. Use settle only for a confirmed terminal result and actual cost. Only FAILED allows a new reservation with retry=True. Reconcile any charges from prior attempts. Mira is reuse-only. The fixture test runs in memory.

## Local processing

Use the installed DCC bridges and the Unity MCP execute_code tool. Always check project path, open scene and existing assets before importing. The Unity bridge creates an instance in the active scene. Use an empty unsaved additive scene within Main for review. Never save that scene over the city. Close it only after validating the generated prefab. Do not resend on timeout without checking the receiving application.

```powershell
npm ci --prefix Tools/AssetFactory --ignore-scripts --no-audit --no-fund
node Tools/AssetFactory/reduce.mjs INPUT.glb Builds/AssetFactory/Mira.glb 80000
python Tools/AssetFactory/transfer.py 60600 Builds/AssetFactory/Mira.glb
```

Use a fresh output path. The limiter targets static indexed textured meshes, with UV protection and a relative error limit. It can stop above budget. Inspect the count and appearance. For the tested single-material Mira source, load prepare.py in Blender MCP and invoke `prepare('Mira','D:/Eternal MMORPG/Builds/AssetFactory/Mira',1.0)`. Height 1 m is for review only. Check material channel assignments before using other sources. For different asset classes select a reviewed triangle limit and generate lower targets from the original as needed. LODGroup assembly is pending.

```powershell
python Tools/AssetFactory/transfer.py 60610 Builds/AssetFactory/Mira/Mira.fbx
python Tools/AssetFactory/pack.py Builds/AssetFactory/Mira Client/Assets/TripoModels/Mira
```

Run prefab.csx via Unity MCP execute_code in the temporary scene. Use only for a fresh single-material import. The prefab keeps the source FBX import rotation. URP Lit takes base color, normal and a metallic/smoothness map. Close the temporary scene without saving. Recheck the original city is clean.

## Placement

placement.plan emits a Unity MCP snippet for a single visual or decoration anchored on a real RW ID. Check the anchor, envelope and actual ground in the editor. Only use occupied, supported slots with a verified model. The grid rejection test alone cannot distinguish water from a solid. Do not unlock a site until the support and physics are verified. Optional replacement disables only a named visual leaf. Generated changes are undoable and unsaved. A changed city pin requires a new survey. Run the shared test and verify the scene build pin before committing integration.

```powershell
dotnet run -c Release --project Tests/RedweirWalkability -- --redweir-gameplay
```

## v1.1 verification and recovery

Keep the single live registry, sources, survey-heron and Masters under D:/EternalAssetFactory/Redweir. Recovery/*.sqlite.bak files are offline snapshots only. migrate.py is a one-time move from v1.0 with writers stopped. Never rerun it to recover missing state. Reconcile with Studio before unlocking dispatch.

From Main run python -B Tools/AssetFactory/cloud_test.py and python -B Tools/AssetFactory/test_placement.py (NumPy). The schema test needs a current authenticated tool inventory in Builds/AssetFactory/tripo-tools.json without credentials. Run survey.csx through Unity MCP only on a clean pinned city. Review the new-survey output against the scene, profile and anchors before replacing the persistent snapshot and updating DIGESTS. Keep UNKNOWN locks closed.

Use budgets.json as review targets. For Mira use reduce.mjs on the existing 80k intermediate with target 15000. Run Blender in background as documented in lod.py with height 3.6 (review scale). Copy LOD0.fbx over Mira.fbx preserving its GUID and copy LOD1 and LOD2 alongside it. lod.csx converts the original single-renderer prefab once. For another asset map materials by FBX slot, set cutouts for foliage and inspect all three levels in Unity. Do not run on a populated hierarchy. Archive high resolution inputs outside Assets.

## Local Unity Bridge only

No redistribution permission established. Obtain Tripo3d_Unity_Bridge-latest.zip locally and verify SHA256 B2B5C84FC780A621B9B985F670DAB5391304B62EBBA82CA5260C9AAD19844532. With the editor closed, extract Tripo3d_Unity_Bridge outside the project. Check package.json for com.tripo3d.unitybridge 1.0.14 (Unity 2021.3 minimum). In Editor/StartupCleanup.cs replace only the class attribute [InitializeOnLoad] with the following line before installation.

    // Local safety: never automatically delete project assets or unrelated cache folders.

Verify there is no other automatic invocation. Copy the patched directory containing package.json to Client/Packages/com.tripo3d.unitybridge if absent. Reopen Main with 6000.7.0f1. Verify the embedded package, bundled websocket-sharp, built-in jsonserialize 1.0.0, lockfile diff and Editor Console. Do not stage the local package or lockfile with Factory.

## Heron pilot

The approved private Studio job used PBR. Reconcile the existing Studio ID before recovery. Never generate this design again by default. Archive under Masters/HeronFountain. Use reduce.mjs at 39500, lod.py at 5.2 metres and extract.py on the reduced GLB with a staging folder and a fresh runtime directory. heron.csx is the one-time RW-UNI-01-001 central artwork replacement. Preserve the basin, water, trigger and existing lock. The current placement survey is survey-heron.
