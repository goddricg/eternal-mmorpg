using System;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public static class FoundationBuild
{
    private const string Bootstrap = "Assets/Scenes/Bootstrap.unity";

    public static void Windows()
    {
        if (!(GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset pipeline))
            throw new InvalidOperationException("Expected URP as the active pipeline.");
        if (!AssetDatabase.IsValidFolder("Assets/Scenes"))
            AssetDatabase.CreateFolder("Assets", "Scenes");
        if (!System.IO.File.Exists(Bootstrap))
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            if (!EditorSceneManager.SaveScene(scene, Bootstrap))
                throw new InvalidOperationException("Could not save Bootstrap.");
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(Bootstrap, true) };
        }
        if (!System.IO.File.Exists("Assets/Resources/Ground.mat"))
            AssetDatabase.CreateAsset(new Material(Shader.Find("Universal Render Pipeline/Unlit")), "Assets/Resources/Ground.mat");
        var active = EditorSceneManager.OpenScene(Bootstrap);
        Debug.Log($"Foundation: {pipeline.name}, {active.path}, roots={active.rootCount}");
        if (active.rootCount != 0)
            throw new InvalidOperationException("Bootstrap must be empty for Phase 002.");
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
            scenes = new[] { Bootstrap },
            locationPathName = Environment.GetEnvironmentVariable("ETERNAL_SIDE_BUILD") == "1"
                ? "../Builds/Client-007d-share/Eternal.exe" : "../Builds/Client/Eternal.exe",
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.Development
        });
        var result = report.summary;
        Debug.Log($"Foundation build: {result.result}, errors={result.totalErrors}, warnings={result.totalWarnings}");
        if (result.result != BuildResult.Succeeded)
            throw new InvalidOperationException("Windows development build failed.");
    }
}
