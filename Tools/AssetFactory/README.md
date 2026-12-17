# Asset Factory · Phase 008-D

Use a single SQLite ledger per city. Keep the live DB, downloaded images and GLBs outside Git. On this workstation the live DB is `Builds/AssetFactory/registry.sqlite`. Preserve it across build cleanup. Queue.csv is a read-only export. A missing DB requires reconciliation with Studio before any submission.

## Intake

Run from the repo root with Python 3.11 and Pillow. Another city can provide factory.json under its source directory with the same rule structure as Redweir.json. First matching batch rule wins.

```powershell
python -B Tools/AssetFactory/registry.py "H:/My Drive/Eternal/Eternal MMORPG/Design/Redweir" Builds/AssetFactory D:/Mimi-Redweir/Drops
python -B Tools/AssetFactory/test_ledger.py Builds/AssetFactory/registry.sqlite
```

The scan validates counts, caches bytes by SHA-256 and checks horizontal image hashes at Hamming distance ≤6. Similarity and local filename matches are review hints. The ledger stores the generation request separately from design placement. The combined hash of source and settings identifies work. Changes to an existing ID require review. Locked is the default for every site.

## Production gates

No cloud credentials or active paid worker are included. Only after SAN approval, use ledger.reserve with the approved job hash and cumulative ceiling, provider quote and verified capacity. Mark submitted with the returned task ID. For an interrupted DISPATCHING state reconcile in Studio first. Never send again on network timeout. Poll RUNNING by task ID. Use settle only for a confirmed terminal result and actual cost. Only FAILED allows a new reservation with retry=True. Reconcile any charges from prior attempts. Mira is reuse-only. The fixture test runs in memory.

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
