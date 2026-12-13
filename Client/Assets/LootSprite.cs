using System.Collections.Generic;
using Eternal.Shared;
using UnityEngine;

// Original procedural placeholder 2D ground-loot icons/sprites (zero external or third-party assets).
internal static class LootSprite
{
    public static Dictionary<string, Sprite> CreateCatalogSprites()
    {
        return new Dictionary<string, Sprite>(System.StringComparer.Ordinal)
        {
            [ItemCatalog.TestMaterial001Id] = CreateCrystalShard(),
            [ItemCatalog.TestMaterial002Id] = CreateRadiantCore()
        };
    }

    // TestMaterial_001: Cyan crystal shard (bottom-center ground pivot).
    private static Sprite CreateCrystalShard()
    {
        string[] pixels =
        {
            ".....##.....",
            "....#hh#....",
            "...#hllh#...",
            "...#lbbh#...",
            "..#llbbbd#..",
            "..#lbbbbd#..",
            ".#llbbddbd#.",
            ".#lbbbdddb#.",
            "..#bbdddd#..",
            "...#dddd#...",
            "....####....",
            "............"
        };

        return BuildSprite(pixels, key => key switch
        {
            '#' => new Color32(18, 42, 62, 255),
            'h' => new Color32(228, 252, 255, 255),
            'l' => new Color32(126, 232, 255, 255),
            'b' => new Color32(46, 178, 232, 255),
            'd' => new Color32(24, 108, 166, 255),
            _ => new Color32(0, 0, 0, 0)
        });
    }

    // TestMaterial_002: Golden/amber radiant core fragment (bottom-center ground pivot).
    private static Sprite CreateRadiantCore()
    {
        string[] pixels =
        {
            "....####....",
            "..##hhhh##..",
            ".#hhllllhh#.",
            ".#hlwwwllh#.",
            "#hlwwwwwlb#.",
            "#hlwllwllbd#",
            "#hllllbbddd#",
            ".#lbbbbddd#.",
            ".#bbdddddd#.",
            "..##dddd##..",
            "....####....",
            "............"
        };

        return BuildSprite(pixels, key => key switch
        {
            '#' => new Color32(68, 34, 12, 255),
            'w' => new Color32(255, 252, 224, 255),
            'h' => new Color32(255, 232, 134, 255),
            'l' => new Color32(255, 192, 58, 255),
            'b' => new Color32(236, 132, 28, 255),
            'd' => new Color32(166, 76, 18, 255),
            _ => new Color32(0, 0, 0, 0)
        });
    }

    private static Sprite BuildSprite(string[] pixels, System.Func<char, Color32> palette)
    {
        int width = pixels[0].Length;
        int height = pixels.Length;
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
        texture.filterMode = FilterMode.Point;
        texture.wrapMode = TextureWrapMode.Clamp;

        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            texture.SetPixel(x, height - 1 - y, palette(pixels[y][x]));
        }

        texture.Apply();
        return Sprite.Create(texture, new Rect(0, 0, width, height), new Vector2(0.5f, 0f), 18f, 0, SpriteMeshType.FullRect);
    }
}
