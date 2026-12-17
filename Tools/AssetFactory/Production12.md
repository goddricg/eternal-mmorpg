# Redweir 008-D production record, 18 December 2026

Main review checkpoint. Runtime library 85, comprising 82 new Studio exports, a Blender oak, the prior Heron pilot and reused Mira. The two Oak Studio requests failed without a model. The first was confirmed returned in usage history and the second reconciled against the account balance. Studio total was 4,980 including pilot, with 1,560 remaining. Keep the failed job history. The deployment row identifies the local replacement. Never resubmit from the cloud job state alone.

## Operation

Use the existing D:/EternalAssetFactory/Redweir registry.sqlite and Production directory. The cloud producer production.py uses Studio via authenticated Codex app-server, a numeric window file (1 to 10) and a single process lock. The approved run is closed. Do not reset the database or remove reservations. A stop file requests cloud shutdown. A pause file inhibits new submissions. Check unknown results by original task or idempotency key before any retry. The ledger retains reservations until reconciliation against a fresh Studio balance.

process_queue.py consumes verified masters. It needs Pillow, Node dependencies from package-lock.json, and Blender 5.3. The local Blender fallback oak.py was used only for the failed oak. Its 512 pixel atlas uses the ten bark and foliage colors from the production palette. RedweirFactoryImport.Enable(true) enables Main Editor batching for the current session. Disable it after processing. receipts.py watch records imports. A stop-local file stops both local loops. Use receipts.py without arguments to export current registry views. Status snapshots from production.py reflect the cloud producer and can precede final local imports. Use queue.csv after collection for per-design state.

The initial pass used the unchanged original reference anchors with empty targets and no overrides under the v1.2 city assembly authorization. Existing Heron stayed locked. The current Placement.csv locks the 24 new parent groups. For future changes, assembly.py requires explicitly unlocked, empty slots, the pinned scene, survey and movement profile. Proposed transforms are separate from historical placements.tsv. Run assemble.csx only on Main with a current proposal. Inspect the unsaved result and check spatial clearance before saving. Retain originals for rollback. Survey and pin updates are separate from placement.

## Checks and release boundary

After reload, check_city.csx verified 87 new instances and 261 renderers. check_library.csx verified 85 prefabs with descending LOD triangle counts. The 41 anchor transforms match the previous survey. The scene diff added 87 prefab instances and disabled 333 authored placeholder renderers. No movement profile change. The placement test now excludes entire locked anchor footprints from vacancy, including space exposed by smaller models.

24 root substitutions, 60 decorations and three vessels passed spatial checks. 16 anchors retain their previous geometry, including playable crossings, gate modules, open public structures and four locations with clearance or map bounds conflicts. The generated meshes for those structures are not cleared for automatic substitution. The existing occlusion fade targets the first renderer under a trigger. Fade behavior on new URP LODs needs in-world review.

Windows Validation12 was needed because Editor Play Mode hit the explicit Redweir command-line guard. The standalone client connected on loopback 48523 and logged REDWEIR_GAMEPLAY_READY. The separate server fixture passed wire tests on 48521. The movement regression found zero differences across 1,039,421 reachable cells. Player-controlled traversal and sustained performance remain unverified. This is a review checkpoint. Final release is pending.
