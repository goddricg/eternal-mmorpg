using System;
using System.IO;
using System.Security.Cryptography;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public static class RedweirProductionBuild
{
    private const string Scene = "Assets/Scenes/ECRV39LateralDryTie/Redweir_FullCity_Sandbox_R2.unity";
    private const string SceneHash = "e16c28f08569dd911742b16983474ab445b57e2c853d8222bb04621a01f91d42";
    private static string Digest(string file)
    {
        byte[] data = file.EndsWith(".unity", StringComparison.Ordinal)
            ? System.Text.Encoding.UTF8.GetBytes(File.ReadAllText(file).Replace("\r\n", "\n"))
            : File.ReadAllBytes(file);
        using var h=SHA256.Create();
        return BitConverter.ToString(h.ComputeHash(data)).Replace("-","").ToLowerInvariant();
    }
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
    public static void Windows()
    {
        string project=Path.GetFullPath(Path.Combine(Application.dataPath,".."));
        string root=Path.GetDirectoryName(project);
        string profile=Path.Combine(root,"Shared","Data","Maps","Redweir_C4b.re003");
        string build=Path.Combine(root,"Builds","Redweir-Client");
        Check(Application.unityVersion=="6000.7.0f1" && Application.isBatchMode &&
              EditorUserBuildSettings.activeBuildTarget==BuildTarget.StandaloneWindows64 &&
              !EditorApplication.isPlayingOrWillChangePlaymode && !EditorApplication.isCompiling &&
              !BuildPipeline.isBuildingPlayer && GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset,
              "Expected standalone Windows URP build context.");
        Check(Digest(Path.Combine(project,Scene))==SceneHash && Digest(profile)==Eternal.Shared.City.ApprovedHash,
              "Redweir authored scene or profile changed.");
        var scene=EditorSceneManager.OpenScene(Scene,OpenSceneMode.Single);
        var city=UnityEngine.Object.FindAnyObjectByType<RedweirCityArt>();
        Check(scene.isLoaded && !scene.isDirty && city && city.pinnedProfile==Eternal.Shared.City.ApprovedHash,
              "Expected saved, pinned Redweir scene.");
        Check(!Directory.Exists(build) && !File.Exists(build),"Redweir build already exists.");
        Directory.CreateDirectory(build);
        var report=BuildPipeline.BuildPlayer(new BuildPlayerOptions {
           scenes=new[]{Scene}, locationPathName=Path.Combine(build,"Eternal.exe"),
           target=BuildTarget.StandaloneWindows64, options=BuildOptions.None
        }).summary;
        Check(report.result==BuildResult.Succeeded && report.totalErrors==0 && report.options==BuildOptions.None,
              "Redweir Windows build failed.");
        Check(Digest(Path.Combine(project,Scene))==SceneHash && Digest(profile)==Eternal.Shared.City.ApprovedHash,
              "Redweir content changed during build.");
        Debug.Log($"REDWEIR_WINDOWS_BUILD scene={SceneHash} profile={Eternal.Shared.City.ApprovedHash} bytes={report.totalSize} warnings={report.totalWarnings}");
    }
}
