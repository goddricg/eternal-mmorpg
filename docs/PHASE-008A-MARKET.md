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

Wait for each step to succeed. When retaining an earlier open market build, set `$env:ETERNAL_MARKET_REVIEW="1"` before the MarketBuild.Windows command and the visual test. This targets Builds/Market-Review and port 47812. Run `Tools/Play-Market-Review.cmd` or `Tools/Play-Market.ps1 -Review` for this side build. Regular builds continue to use Builds/Market and 47808. The server grid test always needs 47808 or an isolated test port. The manual launcher owns a preview server on 127.0.0.1:47808 with a fresh ignored DB per run, and stops it when its last client closes. Use -Players 2 for two windows. The preview uses legacy HELLO/SYNC without an account. Do not supply a gameplay database. Normal sign-in and Map_A/Map_B use the original Bootstrap client and port 47777. Do not run the market tests while playing the preview.

## Data and movement

Shared/Data/Maps/Redweir_MarketSlice.json is embedded once into Shared for both peers. Grid size 64 × 80 at 0.5 units resolves a narrow rail and meter-wide planters without pixel-scale pathfinding. North is +Z. MarketArchitecture creates boxes, roofs, painted cobbles, cloth, river and foliage from module footprints. MarketView renders the same occupancy cells, using the full 32 × 40 extent for the north-up minimap. Yellow marks self, white marks peers and the gold line gives camera heading. Background land and water beyond the border are scenery.

A left click intersects the ground plane. Camera sensitivity defaults to 0.25° per horizontal pixel, adjustable in the Inspector. The first press samples the start of a drag. A drag begun over the minimap is ignored. Camera motion uses the same frame as the displayed player. The visual follows a server-accepted segment at Protocol.MoveSpeed, capped to two ticks (0.5 units) past the last confirmed position and never beyond the accepted target. Connection gaps longer than the cap can still cause pauses. The display has no authority over movement, map or collision. The server checks finite input, bounds and the complete movement segment against closed region rectangles, then checks the segment of each speed-limited substep. Click in several stages to go around a wall. Roof overhangs, trim and tree crowns extend beyond the blocked bases. Physics boxes only choose what fades. Preview spawns do not persist to account saves. There are no warps to the preview.

## PROVISIONAL_VISUAL_VALUE

Select Market in Redweir_MarketSlice.unity. FOV 24°, pitch 36°, distance 22, initial yaw −35°, permitted yaw −55° through 125°. Hold the right mouse button and drag horizontally to rotate. Release to stop. Left-click the ground outside the minimap to walk. A gold ripple marks the last walk click on valid ground for 0.56 seconds. It acknowledges the input, and the server still checks the whole path. Scrolling toward the screen zooms in, scrolling back zooms out and clicking the wheel resets immediately to the default target. The camera eases to each target in 10% increments. At 100% the original distance is 22. IN 150% sets distance to 22 / 1.5 for 1.5× apparent scale at the focus point. OUT 180% uses 22 × 1.8 for 1.8× horizontal coverage there. Neither endpoint changes FOV, pitch, player scale or map boundaries. Minimap clicks and scrolling are ignored. The market no longer reads Q/E. Bootstrap controls are unchanged. The initial direction favors storefront visibility. Fade coverage 0.30 with 120 ms release hold. Tweak sun direction, color, intensity, tint, ambient, fog, river, wind and character scale here. Bloom, ACES and split toning live in AnimeAtmosphereProfile. SAN accepted building/shop scale, road width, character proportions, light and shadow, occlusion readability and minimap alignment. The revised neutral pavers, muted roof and stall colors, end-wall braces, leaf clusters, current and foam need another look. Future districts may add varied architecture, decorations and their own atmosphere. The present grid is the street only. A full city needs expanded map data and a scalable viewport or zoom for readability.

Adventure.py exports five independent RGBA frames. The runtime derives three facing angles by horizontal reflection. The buckle and shoulder detail also change sides, so asymmetric gear should be addressed with the later layered design. Feet are anchored at (64,0), PPU 64, point sampled. No walk-cycle art yet. Shadows combine an alpha-tested silhouette and a contact shape. QA captures use a separate Windows player, never the top view.

## SAN review route

Start at the market, face the windows, turn to both limits and click again. Approach the building on the left, turn until it fades, then clear the obstruction. Walk south of the first house, go west through the gap, then north behind it. Check the river edge, minimap, camera feel, scale, lighting and walking smoothness. Compare with the original map. Hold at 008-A for SAN and Mew / ChatGPT review.
