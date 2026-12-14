using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.Build.Reporting;
using System;

public static class MarketBuild
{
    const string Root="Assets/Art/";
    const string Scene="Assets/Scenes/Redweir_MarketSlice.unity";
    static Material Make(string name)
    {
        string path=Root+"Materials/"+name+".mat";
        var shader=Shader.Find("Redweir/"+name);
        if(!shader || ShaderUtil.ShaderHasError(shader))throw new Exception("Shader error "+name);
        var mat=AssetDatabase.LoadAssetAtPath<Material>(path);
        if(!mat){mat=new Material(shader);AssetDatabase.CreateAsset(mat,path);}
        return mat;
    }
    public static void Windows()
    {
        AdventureImport.Verify();
        var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        var v=new GameObject("Market").AddComponent<MarketView>();
        v.environment=Make("StylizedEnvShader");
        v.water=Make("StylizedWater");
        v.wind=Make("WindSway");
        v.sprite=Make("Sprite25DLit");
        v.pulseShader=Shader.Find("Redweir/MovePulse");
        if(!v.pulseShader)throw new Exception("Missing MovePulse shader");
        if(ShaderUtil.ShaderHasError(v.pulseShader))
        {
            foreach(var message in ShaderUtil.GetShaderMessages(v.pulseShader))
                Debug.LogError($"Shader error MovePulse {message.line} {message.message}");
            throw new Exception("Shader error MovePulse");
        }
        v.frames=new Sprite[5];
        for(int i=0;i<5;i++)
        {
            string path=Root+"Sprites/Adventure"+i+".png";
            var imp=(TextureImporter)AssetImporter.GetAtPath(path);
            imp.textureType=TextureImporterType.Sprite;
            imp.spriteImportMode=SpriteImportMode.Single;
            imp.spritePixelsPerUnit=64;
            imp.filterMode=FilterMode.Point;
            imp.wrapMode=TextureWrapMode.Clamp;
            imp.mipmapEnabled=false;
            imp.textureCompression=TextureImporterCompression.Uncompressed;
            var settings=new TextureImporterSettings();
            imp.ReadTextureSettings(settings);
            settings.spriteAlignment=(int)SpriteAlignment.Custom;
            settings.spritePivot=new Vector2(.5f,0);
            settings.spriteMeshType=SpriteMeshType.FullRect;
            imp.SetTextureSettings(settings);
            imp.SaveAndReimport();
            v.frames[i]=AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if(!v.frames[i] || v.frames[i].pivot!=new Vector2(64,0))throw new Exception("Invalid sprite "+i);
        }
        for(int i=0;i<8;i++)
        {
            var dir=Quaternion.Euler(0,-45*i,0)*Vector3.back;
            if(DirectionalSpriteController.Sector(dir,Vector3.forward,Vector3.right)!=i)throw new Exception("Sector "+i);
        }
        const string file=Root+"Profiles/AnimeAtmosphereProfile.asset";
        var p=AssetDatabase.LoadAssetAtPath<VolumeProfile>(file);
        if(!p)
        {
            p=ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(p,file);
            var bloom=p.Add<Bloom>();
            bloom.threshold.Override(.94f);bloom.intensity.Override(.21f);
            p.Add<Tonemapping>().mode.Override(TonemappingMode.ACES);
            var split=p.Add<SplitToning>();
            split.shadows.Override(new Color(.46f,.48f,.56f));
            split.highlights.Override(new Color(.56f,.52f,.46f));
            foreach(var c in p.components)AssetDatabase.AddObjectToAsset(c,p);
            EditorUtility.SetDirty(p);
        }
        v.profile=p;
        AssetDatabase.SaveAssets();
        if(!System.IO.File.Exists(Scene)) EditorSceneManager.SaveScene(scene,Scene);
        else EditorSceneManager.OpenScene(Scene);
        var folder=Environment.GetEnvironmentVariable("ETERNAL_MARKET_REVIEW")=="1"?"Market-Review":"Market";
        var report=BuildPipeline.BuildPlayer(new BuildPlayerOptions{
            scenes=new[]{Scene},locationPathName="../Builds/"+folder+"/EternalMarket.exe",
            target=BuildTarget.StandaloneWindows64,options=BuildOptions.Development});
        Debug.Log($"MARKET_BUILD {report.summary.result} errors={report.summary.totalErrors} warnings={report.summary.totalWarnings}");
        if(report.summary.result!=BuildResult.Succeeded)throw new Exception("Build failed");
    }
}
