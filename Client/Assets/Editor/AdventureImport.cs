using UnityEditor;
using UnityEngine;
using System;

public sealed class AdventureImport : AssetPostprocessor
{
    const string Folder = "Assets/Resources/Adventure_Male_001/";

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
