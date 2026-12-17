# SAN-RW-WALKABILITY-HOTFIX-001

Main · 17–18 December 2026 (Bangkok) · Unity 6000.7.0f1 URP · .NET 10 x64 · Shared netstandard2.1

Local rollback tag `SAN-RW-WALKABILITY-HOTFIX-001-before` points to `c86631af357e594cc8e43b0a9c5a66652bd52749`. The original checkout was clean. Phase 008-D remains closed.

## Cause and correction

The client built its ground picker and projected characters using the road triangles (bit 32). The authority checked old polygon rings corresponding to bit 64. Large areas rendered by the dry fills, aprons and pads fell outside the supported set. The original validator also only accepted straight segments. The scene's 41 colliders were triggers. There was no need to remesh the city in Blender or introduce a NavMesh.

The Unity MCP survey read world-space mesh triangles from the saved scene. On the existing 1,400 × 1,024 grid with 0.125-unit spacing, the bake combined roads and decks with dry fills, paving and pads outside the river and sea. It removed projected physical obstacles including plinths, railings, towers, supports and counters. The player uses point movement. Clearance uses the rendered 0.80 × 0.55 foot shadow as an elliptical proxy with a cell margin. This is an estimate of body clearance. The landscape backdrop is outside play. Old reserved footprints include usable space around the academy, market and harbor.

Seam smoothing in the shared height samples reduced the peak triangle gradient on eligible cells from 3.102 to 0.459, under the existing 0.5 limit. Road triangles use the resulting heights. The authored dry meshes remain unchanged. The maximum sampled absolute difference from dry geometry off the road is 0.211 units, with 99% within 0.0301 units. A visual foot offset remains possible at seams.

The scene diff updates only the pinned profile. Bit 32 remains the road rendering mask. The invisible picker and client projection use bit 64. Shared code checks every crossed cell, both sides of diagonal corners, finite map bounds and grade. Blocked straight clicks use a four-neighbor search with clear-segment shortcuts. A new leg waits for authoritative arrival on the previous leg. Each leg is an ordinary server-validated MOVE. The legacy rings remain in RE003 for format compatibility.

## Coverage at cell centers

The old polygon test matched all 520,807 old walk flags and formed one component. Of these, 1,094 fell outside current clearance. The denominator is the 1,039,421 eligible cells found by the surface survey. The before overlay marks both missing cells and old permissions failing clearance in yellow. Green represents reachable support, red includes water without a deck, solids, clearance margins and out-of-bounds areas.

| Survey mask | Before | After |
| --- | ---: | ---: |
| D01 Market & Fountain | 102,219 | 137,990 |
| D02 Smith & Workshops | 43,896 | 113,840 |
| D03 West Residential | 79,972 | 230,591 |
| D04 Academy Hill | 46,133 | 163,590 |
| D05 East Riverside | 83,480 | 120,439 |
| D06 Harbor & Estuary | 38,826 | 91,455 |
| Outer dry fill | 15,375 | 67,422 |
| All eligible cells including connecting surfaces | 519,713 | 1,039,421 |
| Coverage | 50.00024% | 100% |
| Yellow cells | 520,802 | 0 |

District counts use individual dry-fill meshes. Totals use the full union including road and deck geometry. 519,708 permissions added, 1,094 removed, net gain 518,614 cells.

## Observed verification

- Shared flood from spawn reached 1,039,421 cells. 4,142,646 directed open edges and 15,038 blocked neighbor checks agreed. 2,345 diagonal corners were rejected both ways. Eight one-neighbor cells at physical edges are reversible. Zero detached walkable components.
- In Unity Play Mode, vertical raycasts at all 1,433,600 centers gave zero misses, zero hits in blocked cells and zero height differences over 0.001. A second projection check against 156 objects including the fountain water, facades and posts found zero walkable centers within them.
- Two completed tours registered fresh accounts and entered the world normally. The real character reached 19/19 and 21/21 targets within 0.1 units of the expected XZ using server SELF updates, including both bridges in both directions, gates, academy, riverbanks and coast. Six arrivals followed Input System mouse clicks alone. For 34 targets the harness briefly centered the camera, called the game's SelectGround and immediately restored the camera. It never assigned the actor position. An initial harness run began before the first valid position and was discarded. The second full tour followed a collider creation order fix. The pre-build Editor console check returned zero errors and warnings. Unity MCP reported a successful Windows build with zero build errors and warnings. Separately the Editor console reported a LightingData compatibility warning after the build and the Editor log mentioned remaining JobTempAlloc allocations on shutdown. No lighting or rendering settings were changed.
- Two authenticated local protocol clients shared a spawn. The server rejected water, fountain, wall, house, off-map, cross-river and cross-fountain requests. A legal move, inventory reply and reconnect at the saved position succeeded.
- Limits keep acceptance PARTIAL. Center samples do not guarantee all camera angles or subcell clearances. No separate stair fixture or Free Vending flow was identified to exercise. Co-spawn demonstrates player overlap. No remote release, database migration or load test.

## Repeat

From the repository root with x64 .NET 10 run `dotnet run -c Release --project Tests/RedweirWalkability -- --redweir-gameplay`. Survey and overlay utilities are in the local evidence package. The matching test package under `Builds/RW001` uses `Tools/Play-Redweir-Hotfix.ps1`, loopback port 48522 and its own Data directory. Register a new local test account. Earlier revisions keep their own accounts and profiles.

Profile SHA-256 `e90289c67b67e9ba0f7da5eabb6a277483f30850edc7cb601cae33bd13b0ab81`

Scene SHA-256 after LF normalization `de5093cd8a47f0fe506efea5e2af8bf60b1e5c9b1876aa30e8ae9a67857d71ab`

For rollback, stop both local processes and restore the prior matching client, server, profile and database as a set. The rollback tag identifies the source state. Never pair a prior city database with this profile.
