using UnityEngine;

// Original test sprite, bottom-center pivot at the soles.
internal static class Traveler
{
    public static Sprite Create(bool back) => Create(back, false);

    public static Sprite Create(bool back, bool remote)
    {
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
            Color32 c = remote ? RemoteColor(key) : LocalColor(key);
            texture.SetPixel(x, pixels.Length - 1 - y, c);
        }
        texture.Apply();
        return Sprite.Create(texture, new Rect(0, 0, 15, pixels.Length), new Vector2(.5f, 0), 14, 0, SpriteMeshType.FullRect);
    }

    private static Color32 LocalColor(char key) => key switch
    {
        '#' => new Color32(31, 27, 47, 255),
        'y' => new Color32(255, 192, 62, 255),
        's' => new Color32(255, 216, 172, 255),
        'r' => new Color32(223, 59, 49, 255),
        'o' => new Color32(140, 69, 40, 255),
        'b' => new Color32(51, 70, 122, 255),
        'w' => new Color32(255, 248, 210, 255),
        _ => new Color32(0, 0, 0, 0)
    };

    private static Color32 RemoteColor(char key) => key switch
    {
        '#' => new Color32(23, 30, 48, 255),
        'y' => new Color32(168, 232, 255, 255),
        's' => new Color32(255, 222, 186, 255),
        'r' => new Color32(46, 158, 214, 255),
        'o' => new Color32(54, 88, 124, 255),
        'b' => new Color32(84, 62, 148, 255),
        'w' => new Color32(232, 250, 255, 255),
        _ => new Color32(0, 0, 0, 0)
    };
}
