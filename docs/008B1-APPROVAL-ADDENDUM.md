# 008-B1 approval addendum, 14 December 2026

This entry supplements the older QA/QA_Report_008B1_Gate06_25D.md inside the immutable delivery. Its pending labels describe an earlier review. No historical file was changed.

| Scope | Decision at handoff |
|---|---|
| Direct 2.5D Adventure_Male_001 Master, Gate 06 | SAN APPROVED |
| Idle | PASS 32/32 at 4 FPS |
| Walk | PASS 48/48 at 9 FPS |
| Registered Paperdoll | PASS South / Front Neutral only, seven slots. Reported silhouette IoU 88.69%. Slots 06 and 07 empty. |
| ZIP and external file manifest | PASS independent hash, path, count and CRC checks |
| Unity Runtime | NOT_VERIFIED at B1 acceptance. See the separate 008-B runtime evidence for subsequent tests. |
| Procedural 3D V1–V3 | FAIL, archived in the source studio for provenance |
| Legacy 3D proportions | NOT_LOCKED |
| 3D armature skinning | NOT_VERIFIED / superseded by 2.5D |
| Animated directional layers | NOT_VERIFIED. Only the South neutral pose has registered layers. |

## Delivery

Mimi / Antigravity supplied Adventure_Male_001_Master_v1.0.zip. SAN authorized the required 128 px runtime assets and socket data for this public feature branch. No independent license grant for reuse is implied. Keep the source archive, references, 512 px masters, historical models, scripts, QA previews and original manifests outside the game repository.

- ZIP size 52,921,221 bytes. SHA-256 `5519FE4EA42CB52586C752ACA82CEABDE9238CC22BB1AC2DABB16ED7A5DBC8CC`.
- External JSON manifest SHA-256 `6e64e2fbbabb3a4974bf8daffa34971a4d71e3f7140d532d312a13868121d3e2`. All 237 entries matched the external index, including sizes and SHA-256. The previous checksum in the initial request is superseded.
- [Normalized runtime data](../Client/Assets/Resources/Adventure_Male_001/Runtime.json) contains five source directions, 50 frame hashes in row-major order, seven layer hashes and sort orders, and six top-left pixel anchors for each unique row. It distinguishes the approved 2.5D art, the 128 px import standard and legacy 3D proportions. Idle South frame zero retains the 52 × 125 px silhouette.

The source animation metadata identifies rows in South, SW, W, NW, N, NE, E, SE order. The camera-relative controller numbers sectors clockwise from South toward East. Only the five unique rows are loaded. East-side projections reflect the baked sprite once, including the accepted side swap for asymmetric details. Socket X becomes 128 − X. No negative scale is applied to the complete assembly.

The rig and alignment metadata agree on draw order from back to front. BaseBody, Clothing, HeadFace, Hair, Accessories, MainHand and OffHand retain their numbered slot identities. Keep the two attachment points unequipped. No animated overlay files are supplied.
