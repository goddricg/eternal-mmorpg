using System;
using UnityEngine;

// Original test sprite, bottom-center pivot at the soles.
// Visual palette is deterministically bound to player/character identity across all clients.
internal static class Traveler
{
    public const int PaletteCount = 4;

    // Preserve identity on the Bootstrap ground marker without tinting approved sprites.
    public static void MarkIdentity(Transform marker, int palette)
    {
        Color[] colors = { new Color32(224,162,74,255), new Color32(90,168,233,255),
            new Color32(58,198,136,255), new Color32(232,123,164,255) };
        var properties = new MaterialPropertyBlock();
        properties.SetColor("_BaseColor", colors[palette]);
        marker.GetComponent<Renderer>().SetPropertyBlock(properties);
    }

    public static int PaletteForEntity(int entityId) =>
        entityId > 0 ? (entityId - 1) % PaletteCount : 0;

    public static int PaletteForIdentity(string tag, int entityId)
    {
        if (string.IsNullOrEmpty(tag) || IsLegacyEntityTag(tag))
            return PaletteForEntity(entityId);

        unchecked
        {
            uint hash = 2166136261u;
            for (int i = 0; i < tag.Length; i++)
            {
                char c = char.ToLowerInvariant(tag[i]);
                hash ^= c;
                hash *= 16777619u;
            }
            return (int)(hash % PaletteCount);
        }
    }

    private static bool IsLegacyEntityTag(string tag)
    {
        int dash = tag.IndexOf('-');
        if (dash < 2 || tag[0] != 'E') return false;
        for (int i = 1; i < dash; i++)
            if (tag[i] < '0' || tag[i] > '9') return false;
        return true;
    }

    public static Sprite Create(bool back) => Create(back, 0);

    public static Sprite Create(bool back, int paletteIndex)
    {
        int palette = ((paletteIndex % PaletteCount) + PaletteCount) % PaletteCount;
        string[] pixels = {
            "......###......",
            "....##yyy##....",
            "...#yywwyyy#...",
            "..#yywwyyyyy#..",
            "..#yyyyyyyyy#..",
            ".#ooooooooooo#.",
            ".#yy#######yy#.",
            ".#y#sssssss#y#.",
            ".#o#ss#ss#s#o#.",
            "..##sssssss##..",
            "...##sssss##...",
            "..#rr#####rr#..",
            ".#rrrwwwwrrr#..",
            ".#rorbbbbbror#.",
            "#ro#bbbybbb#r#.",
            "#o##bbbybbb##o#",
            ".#s#ooooooo#s#.",
            "..##bbbybbb##..",
            "...#########...",
            "....#oo#oo#....",
            "...#ooo#ooo#...",
            "...####.####..."
        };
        var texture = new Texture2D(15, pixels.Length, TextureFormat.RGBA32, false);
        texture.filterMode = FilterMode.Point;
        texture.wrapMode = TextureWrapMode.Clamp;
        for (int y = 0; y < pixels.Length; y++)
        for (int x = 0; x < 15; x++)
        {
            char key = pixels[y][x];
            if (back && y >= 6 && y <= 10 && x >= 4 && x <= 10) key = 'o';
            if (back && y >= 12 && y <= 17 && x >= 4 && x <= 10) key = 'r';
            Color32 c = ColorFor(palette, key);
            texture.SetPixel(x, pixels.Length - 1 - y, c);
        }
        texture.Apply();
        return Sprite.Create(texture, new Rect(0, 0, 15, pixels.Length), new Vector2(.5f, 0), 14, 0, SpriteMeshType.FullRect);
    }

    private static Color32 ColorFor(int palette, char key) => palette switch
    {
        // Palette 0: Gold / Crimson / Navy
        0 => key switch
        {
            '#' => new Color32(31, 27, 47, 255),
            'y' => new Color32(255, 192, 62, 255),
            's' => new Color32(255, 216, 172, 255),
            'r' => new Color32(223, 59, 49, 255),
            'o' => new Color32(140, 69, 40, 255),
            'b' => new Color32(51, 70, 122, 255),
            'w' => new Color32(255, 248, 210, 255),
            _ => new Color32(0, 0, 0, 0)
        },
        // Palette 1: Ice Cyan / Sapphire / Violet
        1 => key switch
        {
            '#' => new Color32(23, 30, 48, 255),
            'y' => new Color32(168, 232, 255, 255),
            's' => new Color32(255, 222, 186, 255),
            'r' => new Color32(46, 158, 214, 255),
            'o' => new Color32(54, 88, 124, 255),
            'b' => new Color32(84, 62, 148, 255),
            'w' => new Color32(232, 250, 255, 255),
            _ => new Color32(0, 0, 0, 0)
        },
        // Palette 2: Mint / Emerald / Forest
        2 => key switch
        {
            '#' => new Color32(24, 38, 34, 255),
            'y' => new Color32(166, 244, 174, 255),
            's' => new Color32(255, 220, 178, 255),
            'r' => new Color32(48, 178, 114, 255),
            'o' => new Color32(46, 102, 74, 255),
            'b' => new Color32(42, 92, 112, 255),
            'w' => new Color32(236, 255, 238, 255),
            _ => new Color32(0, 0, 0, 0)
        },
        // Palette 3: Blossom Pink / Magenta / Plum
        _ => key switch
        {
            '#' => new Color32(42, 24, 44, 255),
            'y' => new Color32(255, 186, 222, 255),
            's' => new Color32(255, 222, 186, 255),
            'r' => new Color32(226, 78, 142, 255),
            'o' => new Color32(126, 54, 88, 255),
            'b' => new Color32(94, 52, 126, 255),
            'w' => new Color32(255, 240, 248, 255),
            _ => new Color32(0, 0, 0, 0)
        }
    };
}
