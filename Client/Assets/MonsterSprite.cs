using System;
using Eternal.Shared;
using UnityEngine;

// Original procedural placeholder 2D sprite for prototype monsters (bottom-center ground pivot).
// Zero external or third-party assets; palette is deterministically tied to server monster identity.
internal static class MonsterSprite
{
    public const int PaletteCount = 2;

    public static int PaletteForMonster(string definitionId, int entityId)
    {
        unchecked
        {
            uint hash = 2166136261u;
            if (!string.IsNullOrEmpty(definitionId))
            {
                for (int i = 0; i < definitionId.Length; i++)
                {
                    hash ^= char.ToLowerInvariant(definitionId[i]);
                    hash *= 16777619u;
                }
            }
            int offset = entityId > MonsterProtocol.EntityIdBase ? (entityId - MonsterProtocol.EntityIdBase - 1) : entityId;
            hash ^= (uint)(offset * 31);
            hash *= 16777619u;
            return (int)(hash % PaletteCount);
        }
    }

    public static Sprite Create(bool back, int paletteIndex)
    {
        int palette = ((paletteIndex % PaletteCount) + PaletteCount) % PaletteCount;
        string[] pixels =
        {
            "....##....##....",
            "...#cc#..#cc#...",
            "...#c#bbbb#c#...",
            "..#bbbbllbbbb#..",
            ".#bbbllllllbbb#.",
            ".#bbllbbbbllbb#.",
            "#bb#ww#bb#ww#bb#",
            "#bb#w##bb#w##bb#",
            "#bbbbbbbbbbbbbb#",
            "#bddddbbbbddddb#",
            ".#bbbbddddbbbb#.",
            ".#ddbbbbbbbbdd#.",
            "..##dddddddd##..",
            "....########...."
        };

        int width = pixels[0].Length;
        int height = pixels.Length;
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
        texture.filterMode = FilterMode.Point;
        texture.wrapMode = TextureWrapMode.Clamp;

        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            char key = pixels[y][x];
            if (back && y >= 5 && y <= 8 && x >= 3 && x <= 12)
                key = (x == 7 || x == 8) ? 'c' : 'd';
            Color32 color = ColorFor(palette, key);
            texture.SetPixel(x, height - 1 - y, color);
        }

        texture.Apply();
        return Sprite.Create(texture, new Rect(0, 0, width, height), new Vector2(0.5f, 0f), 14f, 0, SpriteMeshType.FullRect);
    }

    private static Color32 ColorFor(int palette, char key) => palette switch
    {
        // Palette 0: Coral / Amber Crystal Critter
        0 => key switch
        {
            '#' => new Color32(44, 20, 26, 255),
            'b' => new Color32(226, 88, 72, 255),
            'l' => new Color32(255, 168, 126, 255),
            'd' => new Color32(158, 46, 52, 255),
            'c' => new Color32(255, 220, 96, 255),
            'w' => new Color32(255, 250, 232, 255),
            _ => new Color32(0, 0, 0, 0)
        },
        // Palette 1: Amethyst / Teal Crystal Critter
        _ => key switch
        {
            '#' => new Color32(28, 20, 48, 255),
            'b' => new Color32(142, 84, 212, 255),
            'l' => new Color32(198, 152, 255, 255),
            'd' => new Color32(88, 46, 146, 255),
            'c' => new Color32(96, 236, 214, 255),
            'w' => new Color32(244, 252, 255, 255),
            _ => new Color32(0, 0, 0, 0)
        }
    };
}
