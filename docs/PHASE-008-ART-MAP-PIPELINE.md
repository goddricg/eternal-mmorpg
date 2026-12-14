# Phase 008 Specification — Redweir 2.5D Art, Map & Stylized Anime Atmosphere Pipeline

- **Status**: `PROPOSED / NOT STARTED` — Ready for the Main development pipeline upon **Phase 007-QA** closure and explicit SAN authorization to begin Phase 008.
- **SAN Locked Defaults (2026-12-14)**: Narrow-FOV Perspective (`22°–25°`), `8-Direction` (`5` unique drawn angles + `3` `flipX` mirrors), `128×128 px` frame grid @ `PPU 64` (HD-2D), Bottom-Center `(0.5, 0)` sole pivot, Layered Paperdoll with equipment separation, `Shared/Map.cs` 2D Walkability Grid, and **Genshin-Inspired Stylized Anime Town Atmosphere** on Unity URP (`StylizedEnvShader`, Hand-Painted Low-Noise Textures, `StylizedWater`, `WindSway`, URP Volume `AnimeAtmosphereProfile`, `Sprite25DLit` + `BuildingOcclusionFade`).
- **Authority & Runtime Stack Preserved**: `Unity 6000.7.0f1 URP 17.7.0` (`Client/`), `.NET 10 x64` server-authoritative `WorldState` @ 20 Hz (`Server/`), `.NET Standard 2.1` zero-Unity-dependency contracts (`Shared/`).
- **Primary References**: [AGENTS.md](../AGENTS.md) · [ADR-003.md](ADR-003.md) · [HANDOFF.md](HANDOFF.md)

---

## 1. Clean-Room Reference Policy (What to Reference vs What Is Forbidden)

| Category | Allowed (Reference Only) | Strictly Forbidden (Zero Tolerance) |
| :--- | :--- | :--- |
| **Visual Language** | **Hybrid 2.5D + Anime Atmosphere**: 2D anime-shaded sprites (TalesWeaver-inspired readability) inside a warm, vibrant stylized 3D town (RO classic top-down layout & 180° orbit + **Genshin Impact-inspired stylized cel-shaded lighting, clean hand-painted textures, water, and bloom atmosphere** — without full 360° free-orbit 3D character rigs). | Extracting, converting, decrypting, tracing pixel-for-pixel, or bundling any assets from `.grf`/`.spr`/`.act`/`.gnd`/`.rsw`/`.rsm`/`skin/`/`BGM/` (Ragnarok Online) or `.blk`/`blocks`/`AssetBundles` (Genshin Impact). |
| **Engineering Patterns** | `5+3` mirrored 8-direction billboard math, bottom-center sole pivot `(0.5, 0)`, multi-layer Paperdoll separation, logical walkability cell grid decoupled from 3D visual geometry, Unity URP custom toon/water/wind shaders + Volume post-processing. | Unpacking/bypassing DRM/anti-cheat (`Ragexe.exe`, `GameGuard.des`, Themida, UPX, IL2CPP protection, `HoYoKProtect.sys`) or copying proprietary binary formats/protocols. |
| **Asset Provenance** | Original art authored in `AssetsSource/` or explicitly licensed assets documented in [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md). | Unverified third-party web downloads or ripped copyrighted assets. |

---

## 2. Production Tooling Stack & Folder Pipeline

```text
AssetsSource/                          <-- Raw editable source art (excluded from runtime builds)
├── Sprites/
│   ├── Characters/                    <-- .aseprite / .psd (Body, Hair, Uniforms, Weapons, Shields)
│   ├── Monsters/                      <-- .aseprite / .psd
│   └── Items/                         <-- .aseprite / .psd (Ground loot & UI icons)
├── Maps/
│   ├── Redweir_MarketSlice/           <-- .blend + walkability grid source JSON
│   ├── Props/                         <-- .blend (buildings, stalls, lamp posts, bridges, docks)
│   └── Textures_HandPainted/          <-- .psd / .kra stylized paint sources
└── Audio/                             <-- Original / licensed .wav source stems

        │  (Export & verify via Tools/Validate-ArtPipeline.py + Blender FBX/GLB export)
        ▼

Client/Assets/Art/                     <-- Runtime Unity assets (commit with .meta files)
├── Sprites/                           <-- 32-bit RGBA .png Sprite Sheets + SpriteAtlas + SpriteLibrary
├── Maps/                              <-- Prefabs, Baked Lightmaps, Stylized Water & Terrain Meshes
├── Materials/                         <-- Stylized Toon Env, Water, Wind, 2.5D Sprite & Occlusion Materials
├── Profiles/                          <-- AnimeAtmosphereProfile.asset (URP Volume Post-Processing)
└── Shaders/                           <-- URP 17.7 Custom HLSL / Shader Graph
```

### Software, Unity Packages & Local Automation
1. **2D Sprite & Stylized Texture Authoring**: **Aseprite** (`.aseprite`) or **Photoshop / Clip Studio / Krita** (`.psd`), exporting grid-aligned PNG sheets + clean low-noise hand-painted environment textures.
2. **3D Map & Props**: **Blender 4.x** (`.blend` → `.fbx` / `.glb` with clean UV2 lightmap channels + vertex colors for wind sway weights) + **Unity ProBuilder / Terrain** for layout blockouts.
3. **Unity (`6000.7.0f1`, URP `17.7.0`, `PC_RPAsset` / `PC_Renderer`)**:
   - Leverages already-enabled URP capabilities in `Client/Assets/Settings/` (`HDR`, `2048px Soft Shadows`, `Mixed Lighting`, `SSAO`, `Volume` post-processing).
   - `com.unity.2d.sprite` & `com.unity.2d.animation` (`SpriteAtlas`, `SpriteLibraryAsset`, `SpriteResolver` for Paperdoll layer swapping).
4. **Deterministic Local QA Script (`Tools/Validate-ArtPipeline.py` — zero AI token cost)**:
   - Verifies `128×128 px` grid alignment, bottom-center sole positioning, non-empty frame bounds, tracked `.meta` files, and 1:1 coordinate/cell parity between `Shared/Data/Maps/*.json` and Unity scene geometry.

---

## 3. Character, Monster & Item 2.5D Sprite Standard (SAN Locked)

Replaces the procedural `SetPixel` placeholders in [Traveler.cs](../Client/Assets/Traveler.cs), [MonsterSprite.cs](../Client/Assets/MonsterSprite.cs), and [LootSprite.cs](../Client/Assets/LootSprite.cs) without changing server-authoritative combat, movement, or inventory logic.

### 3.1 Canvas, Pivot & 8-Direction Specification
- **Frame Grid**: **`128×128 px`** per frame at **`PPU = 64`** (`2.0` Unity world units tall; HD-2D crispness aligned with the approved `Adventure` and 6 `Class 1 Cadet` references).
- **Import & Filtering**: `Point (no filter)` for crisp silhouettes (mipmaps disabled), lossless `RGBA 32 bit` source import into `SpriteAtlas`, `WrapMode.Clamp`.
- **Pivot**: Strictly **Bottom-Center (`0.5, 0.0`)** at the soles of the feet — preserving the grounding invariant across `180°` camera orbit.
- **8-Direction Coverage (`5` Drawn Angles + `3` `flipX` Mirrors)**:
  - **Author 5 unique angles**: `South (Front)`, `South-West (Front-Diagonal)`, `West (Side)`, `North-West (Back-Diagonal)`, `North (Back)`.
  - **Mirror 3 angles (`SpriteRenderer.flipX = true`)**: `South-East`, `East`, `North-East`.
  - **Camera-Relative Selector (`DirectionalSpriteController`)**: Replace the 2-way `Vector3.Dot` check in [PrototypeWorld.cs](../Client/Assets/PrototypeWorld.cs), [RemotePlayerView.cs](../Client/Assets/RemotePlayerView.cs), and [MonsterView.cs](../Client/Assets/MonsterView.cs) with `Mathf.Atan2` between entity world `facing` and camera horizontal `forward`/`right`, quantized into 8 × `45°` sectors.

### 3.2 Layered Paperdoll & Equipment Separation Rule
Enforces the `Game Design Record` rule (*"แยกดาบ หอก และโล่ออกจากสไปรต์พื้นฐาน ให้แสดงเฉพาะอุปกรณ์ที่ตัวละครสวมใส่อยู่จริง"*):
- **Child `SpriteRenderer` Stack** wrapped in Unity `SortingGroup` (prevents inter-character layer interleaving):
  1. `Layer 0`: Ground Shadow (`y + 0.01f`).
  2. `Layer 1`: Garment / Cloak (sorting order flips behind/in-front for `North` vs `South` views).
  3. `Layer 2`: Base Body & Class Uniform (`Adventure` / `Blade` / `Spear` / `Shield` / `Bow` / `Dagger` / `Fist` — strictly bare-handed base).
  4. `Layer 3`: Head & Hair (supports deterministic/customizable palette tint).
  5. `Layer 4`: Headgear (optional).
  6. `Layer 5`: Main-Hand Weapon (rendered **only** when actually equipped; never implied by `class_id`).
  7. `Layer 6`: Off-Hand / Shield (rendered **only** when actually equipped).
- **Server-Driven Animation Playback**:
  - `Idle` (2–4 frames @ 4 fps), `Walk` (4–6 frames @ 8–10 fps driven by `ServerMoving` / `AiState.Wander`/`Chase`), `Attack` (4 frames on `TriggerAttackVisual()`), `Hit` (1–2 frames + flash), `Dead` (1–2 fallen frames when `IsDead`).

---

## 4. 3D Map, Camera & Genshin-Inspired Anime Atmosphere (SAN Locked)

Upgrades [Shared/Map.cs](../Shared/Map.cs) and client rendering in [PrototypeWorld.cs](../Client/Assets/PrototypeWorld.cs) while maintaining **100% Server Authority**.

### 4.1 Dual-Layer Map Model (`Shared` Logic vs `Unity` Visuals)
1. **Server & Shared Collision (`Shared/Map.cs`, `.NET Standard 2.1`)**:
   - Upgrade from single AABB `Limits` to data-driven `MapDefinition` files (`Shared/Data/Maps/*.json`) embedded in `Eternal.Shared.dll`:
     - Map bounds (`Width`, `Depth`), `CellSize` (e.g., `0.5` or `1.0` u), `IsSafeZone`, `SpawnPoints`, `WarpGates`.
     - **2D Cell Bitmask Grid** (`Walkable`, `Blocked`, `Water`, `SafeZone`, `WarpZone`, optional `Height`).
   - `WorldState`, `Player`, `MonsterInstance`, `CombatEngine`, and `WorldInventory` enforce movement, melee range, pickup range, and AI detour/pathing strictly against this server grid.
2. **Genshin-Inspired Stylized Anime Town Atmosphere (`Unity 6000.7.0f1 URP 17.7.0`)**:
   - **Hand-Painted Low-Noise Textures**: Clean stylized textures for cobblestone paths, plaster walls, terracotta roofs, and timber (avoiding harsh photoreal noise so `128×128 px` 2D characters pop crisply).
   - **Toon / Cel-Shaded Environment Shader (`StylizedEnvShader`)**: 2–3-step soft shadow ramp pairing **Warm Sun Key Light** with **Cool Sky/Violet-Blue Shadow Tint** (airy Mondstadt-style vibrant shadows instead of muddy grey), plus subtle **Rim Light** on stone edges, roofs, and foliage.
   - **Stylized River Water & Wind Sway (`StylizedWater` + `WindSway`)**: Depth-gradient turquoise river water with shoreline/bridge foam along Redweir's riverfront, plus vertex wind sway on trees, flowerbeds, grass, and market banners.
   - **URP Anime Post-Processing (`AnimeAtmosphereProfile.asset` built on `PC_RPAsset` HDR + 2048px Soft Shadows + SSAO)**:
     - Soft thresholded **Bloom** on sunlit roofs, market lanterns, and water speculars.
     - **ACES Tonemapping + Split Toning** (warm cream highlights / cool pastel blue-violet shadows).
     - Subtle **Atmospheric Distance/Height Fog** creating airy depth separation across the town.
   - **2D-to-3D Lighting Harmony (`Sprite25DLit`) & Camera Occlusion (`BuildingOcclusionFade`)**:
     - `Sprite25DLit`: Double-sided Alpha-Clipped URP shader sampling the same Warm Key Light, Cool Shadow Tint, and Ambient Probe as 3D buildings, casting/receiving shadows without Z-fighting so 2D sprites feel naturally grounded in the anime 3D town.
     - `BuildingOcclusionFade`: Camera-to-Player ray/sphere probe smoothly transitions occluding walls/roofs (`Occludable` tag) to dithered transparency (`alpha ~0.30`) or reveals a player silhouette throughout `180°` orbit.

### 4.2 Camera Projection Standard (Locked)
- **Narrow-FOV Perspective (`FOV 22°–25°`)**: Distance `20–24 u`, pitch `34°–38°`, base yaw `35° + [-90°..+90°]` via `Q/E` orbit — provides true 3D depth parallax on buildings, bridges, and atmospheric fog while keeping `128×128 px` 2D sprites crisp and natural without requiring full 360° free-look 3D character rigs.

---

## 5. Sub-Phase Execution Sequence (When Phase 008 Is Authorized)

1. **`008-A` — Tooling, Stylized URP Shaders & One-Street Vertical Slice (`Redweir_MarketSlice`)**:
   - Implement `Shared` Walkability Grid loader, `Tools/Validate-ArtPipeline.py`, `StylizedEnvShader`, `StylizedWater`, `WindSway`, `Sprite25DLit`, `BuildingOcclusionFade`, `AnimeAtmosphereProfile`, Perspective `22°–25°` camera, and `DirectionalSpriteController`.
   - **Acceptance Gate (from `Game Design Record`)**: Walk 1 original `Adventure` character in front of and behind a 3D building while orbiting `180°`; verify 8-dir sprite angles, grounded soles (`y = 0`), Genshin-feel lighting harmony, occlusion fade, and server-enforced wall collision.
2. **`008-B` — Layered Paperdoll, Animations & Monster/Loot Sprites**:
   - Author original `128×128` 8-dir anime-shaded sheets (`Adventure`, starter mob, ground loot) in `AssetsSource/`; integrate `Body + Hair + Weapon` layers and server-driven `Idle/Walk/Attack/Hit/Dead` animations with Phase `007` protocol compatibility.
3. **`008-C` — Full Redweir Town Assembly & Navigation Parity**:
   - Assemble the approved Top-View Redweir layout (South Gate → Central Market → NE Academy & Training Yard → East Harbor) with riverfront stylized water, foliage sway, baked lightmaps, and multi-client multiplayer/combat/loot verification inside the 3D town.

## 6. Approved 008-A addendum, 14 December 2026

This amendment supersedes the Q/E binding in §4.2 for the Phase 008 market. It records the mouse controls accepted in Market-Review (6da9d21) and retained in 3253047. It leaves the earlier Bootstrap maps unchanged.

| Mouse action | Approved behavior |
|---|---|
| Left-click ground inside the map bounds | Send a walk request. A gold pulse marks the click for 0.56 s. The server validates bounds, obstacles and the complete path. |
| Hold right and drag horizontally | Orbit through 180° total, limited to ±90° around the 35° yaw reference. Default sensitivity is 0.25° per horizontal pixel. |
| Scroll up | Increase apparent size from 100% to 150% in steps of 10 percentage points. |
| Scroll down | Increase visible width from 100% to 180% in steps of 10 percentage points. |
| Press the wheel | Restore the 100% view at 22 units. Pitch stays at 36° and vertical FOV at 24° throughout zoom. |

The north-up minimap uses the shared walkability grid. It blocks ground clicks, wheel controls and starting an orbit over the panel. Right-drag suppresses movement clicks. Preserve the approved scale, palette, light, riverbank, foliage, fade, sprite grounding and movement feel. The approved area is one market street.

### 6.1 Workstation tooling

The verified local Blender version is 5.3.1 (build 6dba84d904e6), installed by Mimi. This updates the 4.x tooling reference in §2 for the current workstation. A factory-default background CLI test exported a two-unit cube to binary FBX and GLB and imported each into an empty scene. Each produced one mesh with the original dimensions. Probe outputs remain outside the art tree. No production mesh was substituted.

### 6.2 Next approval

008-B remains on hold until SAN passes the Customization & Design Approval Gate for Character Sprite, Animation and Layered Paperdoll.
