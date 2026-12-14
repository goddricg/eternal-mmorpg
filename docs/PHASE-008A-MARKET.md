# Redweir market preview • 008-A

SAN approved the north-up Redweir plan as a layout reference. See [the source image](../AssetsSource/Maps/Redweir_MarketSlice/Redweir-TopView-v1.png). The south road approaches the market, residential blocks lie to the west, the river and quays to the east, and training grounds to the northeast. Only one stretch of street is playable. No full-city travel, classes, quests, paperdoll equipment or economy were added.

## Reproduce on Windows x64

From the repository root with Unity 6000.7.0f1 closed, use PowerShell. This pipeline uses URP 17.7.0, .NET 10 x64, the existing netstandard2.1 Shared project, Python 3.11 and Pillow 12.3. Supply the installed Editor path if different.

```powershell
. .\Tools\Enter-Development.ps1
.\Tools\Publish-Server.ps1
python -B Tools/Validate-ArtPipeline.py --export
$editor='D:\Unity\Editors\6000.7.0f1\6000.7.0f1\Editor\Unity.exe'
& $editor -batchmode -quit -projectPath "$PWD\Client" -buildTarget Win64 -executeMethod MarketBuild.Windows -logFile "$PWD\Builds\phase008a-market-build.log" | Out-Host
& $editor -batchmode -quit -projectPath "$PWD\Client" -buildTarget Win64 -executeMethod FoundationBuild.Windows -logFile "$PWD\Builds\phase008a-base-final.log" | Out-Host
python -B Tools/Validate-ArtPipeline.py
python -B Tests/phase008a.py
python -B Tests/phase008a_visual.py
.\Tools\Play-Market.ps1
```

Wait for each step to succeed. The manual launcher owns a preview server on 127.0.0.1:47808 with a fresh ignored DB per run, and stops it when its last client closes. Use -Players 2 for two windows. The preview uses legacy HELLO/SYNC without an account. Do not supply a gameplay database. Normal sign-in and Map_A/Map_B use the original Bootstrap client and port 47777. Do not run the market tests while playing the preview.

## Data and movement

Shared/Data/Maps/Redweir_MarketSlice.json is embedded once into Shared for both peers. Grid size 64 × 80 at 0.5 units resolves a narrow rail and meter-wide planters without pixel-scale pathfinding. North is +Z. MarketArchitecture creates boxes, roofs, painted cobbles, cloth, river and foliage from module footprints. MarketView renders the same occupancy cells, using the full 32 × 40 extent for the north-up minimap. Yellow marks self, white marks peers and the gold line gives camera heading. Background land and water beyond the border are scenery.

A click intersects the ground plane. The server checks finite input, bounds and the complete movement segment against closed region rectangles, then checks the segment of each speed-limited substep. Click in several stages to go around a wall. Roof overhangs, trim and tree crowns extend beyond the blocked bases. Physics boxes only choose what fades. Preview spawns do not persist to account saves. There are no warps to the preview.

## PROVISIONAL_VISUAL_VALUE

Select Market in Redweir_MarketSlice.unity. FOV 24°, pitch 36°, distance 22, initial yaw −35°, permitted yaw −55° through 125°. Q and E rotate, click outside the minimap to walk. The initial direction favors storefront visibility. Fade coverage 0.30 with 120 ms release hold. Tweak sun direction, color, intensity, tint, ambient, fog, river, wind and character scale here. Bloom, ACES and split toning live in AnimeAtmosphereProfile. The original building palette, roofs, stalls, road width, plant density, simplified painted surface marks and sprite proportions require visual review.

Adventure.py exports five independent RGBA frames. The runtime derives three facing angles by horizontal reflection. The buckle and shoulder detail also change sides, so asymmetric gear should be addressed with the later layered design. Feet are anchored at (64,0), PPU 64, point sampled. No walk-cycle art yet. Shadows combine an alpha-tested silhouette and a contact shape. QA captures use a separate Windows player, never the top view.

## SAN review route

Start at the market, face the windows, turn to both limits and click again. Approach the building on the left, turn until it fades, then clear the obstruction. Walk south of the first house, go west through the gap, then north behind it. Check the river edge, minimap, camera feel, scale, lighting and walking smoothness. Compare with the original map. Hold at 008-A for SAN and Mew / ChatGPT review.
