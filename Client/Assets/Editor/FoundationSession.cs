using MCPForUnity.Editor.Services;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class FoundationSession
{
    // Explicit command-line entry point. Never start a server on project load.
    public static async void Connect()
    {
        const string url = "http://127.0.0.1:8080";
        if (EditorPrefs.GetString("MCPForUnity.HttpTransportScope", "local") != "local" ||
            EditorPrefs.GetString("MCPForUnity.HttpUrl", url) != url ||
            !EditorPrefs.GetBool("MCPForUnity.UseHttpTransport", true))
        {
            Debug.LogError("Select local HTTP on 127.0.0.1:8080 before connecting.");
            return;
        }
        const string path = "Assets/Scenes/Bootstrap.unity";
        if (System.IO.File.Exists(path) && !EditorSceneManager.GetActiveScene().isDirty)
            EditorSceneManager.OpenScene(path);
        bool connected = await MCPServiceLocator.Bridge.StartAsync();
        Debug.Log($"Foundation local MCP connected={connected}");
    }
}
