using System;
using UnityEngine;

// Cute procedural pixel-art hand cursor for ground loot hover & animated click-grabbing feedback (Phase 007-F).
internal sealed class LootCursor : IDisposable
{
    private const int Size = 32;
    private static readonly Vector2 Hotspot = new Vector2(10f, 4f);

    private Texture2D openHandTex;
    private Texture2D grabHandTex;
    private Texture2D appliedCursor;
    private bool hasAppliedCursor;
    private float clickAnimTimer;
    private bool clickAlternator;
    private bool disposed;

    // 24x24 cute open palm / splayed fingers art, scaled/padded cleanly into 32x32 RGBA32 with crisp dark outline + pink cuff.
    private static readonly string[] OpenHandRows =
    {
        "........###.............",
        ".......#WWW#...###......",
        ".......#WWW#..#WWW#.....",
        ".......#WWW#..#WWW#.....",
        "..###..#WWW#..#WWW#.###.",
        ".#WWW#.#WWW#..#WWW##WWW#",
        ".#WWW#.#WWWW##WWWW##WWW#",
        ".#WWWW##WWWWWWWWWW##WWW#",
        "..#WWWWWWWWWWWWWWWWWWWW#",
        "..#WWWWWWWWWWWWWWWWWWWW#",
        "...#WWWWWWWWWWWWWWWWWW#.",
        ".###WWWWWWWSWWWWWSWWWW#.",
        "#WWWWWWWWWSWWWWWSWWWW#..",
        "#WWWWWWWWWWWWWWWWWWWW#..",
        ".#WWWWWWWWWWWWWWWWWW#...",
        "..#WWWWWWWWWWWWWWWW#....",
        "...##WWWWWWWWWWWW##.....",
        ".....#WWWWWWWWWW#.......",
        ".....#PPPPPPPPPP#.......",
        ".....#PHHHHHHHHP#.......",
        "......##########........",
        "........................",
        "........................",
        "........................",
    };

    // 24x24 cute closed/grabbing hand art (fingers curled down pinching/grabbing).
    private static readonly string[] GrabHandRows =
    {
        "........................",
        "........................",
        "........................",
        "......####..####..####..",
        ".....#WWWW##WWWW##WWWW#.",
        "....#WWWWWWWWWWWWWWWWWW#",
        "...#WWWWSWWWWWSWWWWWSWW#",
        "..##WWWW#WWWW##WWWW#WWW#",
        ".#WW#WW#S###S##S###S##W#",
        "#WWWW##WWWWWWWWWWWWWWWW#",
        "#WWWWWWWWWWWWWWWWWWWWWW#",
        "#WWWWWSWWWWWSWWWWWSWWW#.",
        ".#WWWWWWWWWWWWWWWWWWWW#.",
        "..#WWWWWWWWWWWWWWWWWW#..",
        "...##WWWWWWWWWWWWWW##...",
        ".....#WWWWWWWWWWWW#.....",
        ".....#WWWWWWWWWWWW#.....",
        ".....#PPPPPPPPPPPP#.....",
        ".....#PHHHHHHHHHHP#.....",
        "......############......",
        "........................",
        "........................",
        "........................",
        "........................",
    };

    // Defer Texture2D creation until Update() so field initialization on MonoBehaviour stays Unity-safe.
    private void EnsureTextures()
    {
        if (openHandTex == null) openHandTex = BuildCursorTexture(OpenHandRows);
        if (grabHandTex == null) grabHandTex = BuildCursorTexture(GrabHandRows);
    }

    public void NotifyLootClick()
    {
        clickAlternator = !clickAlternator;
        clickAnimTimer = 0.42f;
    }

    public void Update(bool hoveringLoot, bool mouseHeldOnLoot, bool interactingWithLoot, float dt)
    {
        if (disposed || Application.isBatchMode) return;
        EnsureTextures();

        if (clickAnimTimer > 0f)
            clickAnimTimer = Mathf.Max(0f, clickAnimTimer - Mathf.Max(0f, dt));

        Texture2D target = null;
        if (clickAnimTimer > 0f)
        {
            // Animate cute Grab <-> Open hand while picking up loot (~9.5 Hz snappy pinch cycle).
            int step = Mathf.FloorToInt((0.42f - clickAnimTimer) / 0.105f);
            target = (step % 2 == 0) ? grabHandTex : openHandTex;
        }
        else if (mouseHeldOnLoot)
        {
            target = grabHandTex;
        }
        else if (hoveringLoot || interactingWithLoot)
        {
            target = openHandTex;
        }

        if (!hasAppliedCursor || appliedCursor != target)
        {
            hasAppliedCursor = true;
            appliedCursor = target;
            Cursor.SetCursor(target, target != null ? Hotspot : Vector2.zero, CursorMode.Auto);
        }
    }

    public void ResetCursor()
    {
        clickAnimTimer = 0f;
        if (hasAppliedCursor && appliedCursor != null && !Application.isBatchMode)
            Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
        appliedCursor = null;
        hasAppliedCursor = false;
    }

    public void Dispose()
    {
        if (disposed) return;
        ResetCursor();
        disposed = true;
        if (openHandTex != null) UnityEngine.Object.Destroy(openHandTex);
        if (grabHandTex != null) UnityEngine.Object.Destroy(grabHandTex);
    }

    private static Texture2D BuildCursorTexture(string[] rows)
    {
        var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };

        var pixels = new Color32[Size * Size];
        Color32 transparent = new Color32(0, 0, 0, 0);
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = transparent;

        Color32 outline = new Color32(62, 34, 52, 255);      // soft plum-brown outline
        Color32 handFill = new Color32(255, 250, 246, 255);   // warm creamy-white glove
        Color32 handShade = new Color32(246, 214, 224, 255);  // subtle cute pink-cream crease
        Color32 cuffPink = new Color32(255, 146, 186, 255);   // pastel pink cuff
        Color32 cuffLight = new Color32(255, 198, 220, 255);  // soft cuff highlight

        int offsetX = 4;
        int offsetY = 4;

        for (int r = 0; r < rows.Length && r + offsetY < Size; r++)
        {
            string row = rows[r];
            int py = Size - 1 - (r + offsetY);
            for (int c = 0; c < row.Length && c + offsetX < Size; c++)
            {
                Color32 col = row[c] switch
                {
                    '#' => outline,
                    'W' => handFill,
                    'S' => handShade,
                    'P' => cuffPink,
                    'H' => cuffLight,
                    _ => transparent
                };
                if (col.a == 0) continue;
                pixels[py * Size + (c + offsetX)] = col;
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply(false, false);
        return tex;
    }
}
