using UnityEditor;
using UnityEngine;
using System;

public sealed class AdventureImport : AssetPostprocessor
{
    const string Folder = "Assets/Resources/Adventure_Male_001/";
    // v2 already contains the SW head correction. No pixel postprocessing.
    public override uint GetVersion() => 2;

    static int Size(string path)
    {
        string relative = path.Substring(Folder.Length);
        if (relative.StartsWith("512/", StringComparison.Ordinal)) return 512;
        if (relative.StartsWith("256/", StringComparison.Ordinal)) return 256;
        return 128;
    }

    void OnPreprocessTexture()
    {
        if (!assetPath.StartsWith(Folder, StringComparison.Ordinal)) return;
        var importer = (TextureImporter)assetImporter;
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.spritePixelsPerUnit = Size(assetPath) / 2;
        importer.sRGBTexture = true;
        importer.filterMode = FilterMode.Bilinear;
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
        if (ids.Length != 171) throw new Exception("Expected 171 textures, found " + ids.Length);
        foreach (string id in ids)
        {
            string path = AssetDatabase.GUIDToAssetPath(id);
            int size = Size(path);
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            if (!sprite || sprite.rect.size != new Vector2(size,size) || sprite.pixelsPerUnit != size/2 ||
                sprite.pivot != new Vector2(size/2,0) || sprite.texture.filterMode != FilterMode.Bilinear ||
                sprite.texture.format != TextureFormat.RGBA32 || sprite.texture.mipmapCount != 1 ||
                !importer.sRGBTexture || !importer.alphaIsTransparency || importer.mipmapEnabled || importer.textureCompression != TextureImporterCompression.Uncompressed)
                throw new Exception("Invalid Adventure sprite import: " + path);
        }
        Debug.Log("ADVENTURE_IMPORT PASS textures=171 RGBA32 sRGB 128/256/512 Bilinear pivot=bottom-center no-mips uncompressed");
    }
}
