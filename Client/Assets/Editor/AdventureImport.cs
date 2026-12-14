using UnityEditor;
using UnityEngine;
using System;

public sealed class AdventureImport : AssetPostprocessor
{
    const string Folder = "Assets/Resources/Adventure_Male_001/";
    const string DiagonalWalk = Folder + "Walk_SouthWest_0";
    const string DiagonalIdle = Folder + "Idle_SouthWest_00.png";

    // Only the six SW sources (also used for SE) need registration. Keep the
    // PNGs untouched and bake once so both players use the same cached sprites.
    void OnPostprocessTexture(Texture2D texture)
    {
        if (!assetPath.StartsWith(DiagonalWalk, StringComparison.Ordinal)) return;
        int frame = assetPath[DiagonalWalk.Length] - '0';
        int[] dx = { 0, -1, 0, 1, -1, 1 };
        int[] bob = { 1, 1, 3, 1, 0, 2 };
        if (frame < 0 || frame >= dx.Length || texture.width != 128 || texture.height != 128)
            throw new Exception("Unexpected diagonal walk frame " + assetPath);
        context.DependsOnSourceAsset(DiagonalIdle);
        var idle = new Texture2D(2,2,TextureFormat.RGBA32,false);
        try
        {
            if (!idle.LoadImage(System.IO.File.ReadAllBytes(DiagonalIdle)) || idle.width != 128 || idle.height != 128)
                throw new Exception("Invalid diagonal reference");
            var head = idle.GetPixels32();
            var walk = texture.GetPixels32();
            var result = new Color32[walk.Length];
            // Top-origin rows. Register the unchanged Idle head just above
            // the scarf. Move the scarf up seven rows and ease that offset
            // out through the tunic and thighs. Boots and sole stay fixed.
            for (int y = 0; y < 128; y++)
            {
                int dest = (127-y)*128;
                if (y < 48 + bob[frame])
                {
                    int sy = y - bob[frame];
                    if (sy >= 0) Array.Copy(head,(127-sy)*128+32,result,dest+32+dx[frame],64);
                    continue;
                }
                int shift = Mathf.RoundToInt(7 * Mathf.InverseLerp(105,60,y));
                Array.Copy(walk,(127-y-shift)*128,result,dest,128);
            }
            texture.SetPixels32(result);
            texture.Apply(false);
        }
        finally { UnityEngine.Object.DestroyImmediate(idle); }
    }

    void OnPreprocessTexture()
    {
        if (!assetPath.StartsWith(Folder, StringComparison.Ordinal)) return;
        var importer = (TextureImporter)assetImporter;
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.spritePixelsPerUnit = 64;
        importer.filterMode = FilterMode.Point;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.mipmapEnabled = false;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.alphaIsTransparency = true;
        var settings = new TextureImporterSettings();
        importer.ReadTextureSettings(settings);
        settings.spriteAlignment = (int)SpriteAlignment.Custom;
        settings.spritePivot = new Vector2(.5f, 0);
        settings.spriteMeshType = SpriteMeshType.FullRect;
        importer.SetTextureSettings(settings);
        var platform = importer.GetDefaultPlatformTextureSettings();
        platform.format = TextureImporterFormat.RGBA32;
        importer.SetPlatformTextureSettings(platform);
    }

    public static void Verify()
    {
        var ids = AssetDatabase.FindAssets("t:Texture2D", new[] { Folder.TrimEnd('/') });
        if (ids.Length != 57) throw new Exception("Expected 57 textures, found " + ids.Length);
        foreach (string id in ids)
        {
            string path = AssetDatabase.GUIDToAssetPath(id);
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            if (!sprite || sprite.rect.size != new Vector2(128,128) || sprite.pixelsPerUnit != 64 ||
                sprite.pivot != new Vector2(64,0) || sprite.texture.filterMode != FilterMode.Point ||
                sprite.texture.format != TextureFormat.RGBA32 || sprite.texture.mipmapCount != 1 ||
                importer.mipmapEnabled || importer.textureCompression != TextureImporterCompression.Uncompressed)
                throw new Exception("Invalid Adventure sprite import: " + path);
        }
        Debug.Log("ADVENTURE_IMPORT PASS textures=57 RGBA32 128x128 Point PPU=64 pivot=64,0 no-mips uncompressed");
    }
}
