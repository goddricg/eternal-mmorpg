using System;
using System.Collections.Generic;
using Eternal.Shared;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using V2 = System.Numerics.Vector2;

// Presentation only. The game session and all wire state belong to PrototypeWorld/LocalConnection.
internal sealed class RedweirGameplayPresentation : IDisposable
{
    internal const string SceneName = "Redweir_FullCity_Sandbox_R2";
    internal const string LaunchFlag = City.ModeFlag;
    internal static readonly bool Requested = Array.IndexOf(Environment.GetCommandLineArgs(), LaunchFlag) >= 0;
    private const int SurfaceLayer = 8;
    private const float FarClip = 625f;
    private readonly RedweirCityArt art;
    private readonly City surface;
    private readonly GameObject floor;
    private readonly Mesh mesh;
    private readonly MeshCollider collider;
    private readonly Material ground;
    private readonly Texture2D minimap;
    private readonly List<BuildingOcclusionFade> walls = new();
    private float orbitYaw = -35f, followDistance = 22f;
    private bool visible;
    internal Camera Camera { get; }
    internal bool Overview { get; private set; }
    internal bool IsSurface(City value) => ReferenceEquals(surface, value);
 
    internal static bool TryFindPinnedScene(out RedweirCityArt art, out Camera camera, out string detail)
    {
        art = null;
        camera = null;
        detail = "Wrong scene for " + LaunchFlag;
        if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != SceneName) return false;
        var arts = UnityEngine.Object.FindObjectsByType<RedweirCityArt>();
        var cameras = UnityEngine.Object.FindObjectsByType<Camera>();
        detail = "Expected exactly one RedweirCityArt and one camera";
        if (arts.Length != 1 || cameras.Length != 1 || !cameras[0].isActiveAndEnabled ||
            cameras[0].transform.IsChildOf(arts[0].transform)) return false;
        detail = "RE003 profile is absent or differs from the authored city";
        try
        {
            if (City.Active == null || string.IsNullOrEmpty(arts[0].pinnedProfile) ||
                !string.Equals(City.Active.Hash, arts[0].pinnedProfile, StringComparison.Ordinal)) return false;
        }
        catch (Exception ex)
        {
            detail += " (" + ex.GetType().Name + ")";
            return false;
        }
        art = arts[0];
        camera = cameras[0];
        detail = string.Empty;
        return true;
    }

    internal RedweirGameplayPresentation()
    {
        if (!TryFindPinnedScene(out art, out var camera, out var detail))
            throw new InvalidOperationException(detail);
        Camera = camera;
        surface = City.Active;
        var originalGround = Resources.Load<Material>("Ground");
        if (!originalGround) throw new InvalidOperationException("Redweir Ground material missing");
        ground = new Material(originalGround);
        if (!ColorUtility.TryParseHtmlString("#D7BC8F", out Color tint))
            throw new InvalidOperationException("Invalid ground tint");
        ground.color = tint;
        minimap = new Texture2D(surface.nx, surface.nz, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
        var pixels = new Color32[surface.bits.Length];
        Color32 walk = new Color(.99f, .82f, .55f);
        Color32 other = new Color(.08f, .16f, .2f);
        int surfaceCells = 0;
        for (int n = 0; n < surface.bits.Length; n++)
        {
            byte flags = surface.bits[n];
            pixels[n] = (flags & 64) != 0 ? walk : other;
            if ((flags & 32) != 0) surfaceCells++;
        }
        minimap.SetPixels32(pixels);
        minimap.Apply();
        var vertices = new Vector3[checked(surfaceCells * 4)];
        var triangles = new int[checked(surfaceCells * 6)];
        int v=0, at=0;
        int stride=surface.nx+1;
        for (int j=0;j<surface.nz;j++)
        for (int i=0;i<surface.nx;i++)
        {
            if ((surface.bits[i+j*surface.nx]&32)==0) continue;
            int a=v;
            for (int t=0;t<4;t++)
            {
                int u=i+t%2, yy=j+t/2;
                vertices[v++]=new Vector3(surface.x+u*surface.s,surface.heights[u+yy*stride],surface.z+yy*surface.s);
            }
            triangles[at++]=a;triangles[at++]=a+2;triangles[at++]=a+1;
            triangles[at++]=a+1;triangles[at++]=a+2;triangles[at++]=a+3;
        }
        if (v==0||v!=vertices.Length||at!=triangles.Length) throw new InvalidOperationException("Redweir mesh index mismatch");
        mesh = new Mesh { name = "RE003 gameplay shared triangles", indexFormat = IndexFormat.UInt32 };
        mesh.vertices = vertices;
        mesh.triangles = triangles;
        mesh.RecalculateNormals();
        floor = new GameObject("RE shared triangles");
        floor.layer = SurfaceLayer;
        floor.AddComponent<MeshFilter>().sharedMesh = mesh;
        floor.AddComponent<MeshRenderer>().sharedMaterial = ground;
        collider = floor.AddComponent<MeshCollider>();
        collider.sharedMesh = mesh;
        if (art.buildingVisuals)
        {
            foreach (var anchor in art.buildingVisuals.GetComponentsInChildren<BoxCollider>(true))
            {
                var renderer = anchor.GetComponentInChildren<MeshRenderer>(true);
                if (renderer) walls.Add(new BuildingOcclusionFade(anchor, renderer));
            }
        }
        // Initial mode is lobby; keep scene art/floor out of the orthographic background.
        visible = true;
        SetVisible(false);
        Debug.Log($"REDWEIR_GAMEPLAY_READY cameras=1 profile={surface.Hash} collider={surfaceCells}x2 buildings={art.instanceCount}");
    }

    internal void SetVisible(bool value)
    {
        if (visible == value) return;
        visible = value;
        art.gameObject.SetActive(value);
        floor.SetActive(value);
        Overview = false;
        Camera.orthographic = !value;
        Camera.orthographicSize = 5.8f;
        Camera.clearFlags = CameraClearFlags.SolidColor;
        Camera.backgroundColor = value ? new Color(.10f, .24f, .31f) : new Color(.07f, .095f, .15f);
        Camera.fieldOfView = 24f;
        if (value) { Physics.SyncTransforms(); }
    }

    internal void MoveCamera(Vector3 feet, float keyboardTurn)
    {
        var keyboard = Keyboard.current;
        if (keyboard != null && keyboard.oKey.wasPressedThisFrame) Overview = !Overview;
        var mouse = Mouse.current;
        orbitYaw = Mathf.Clamp(orbitYaw + keyboardTurn, -125f, 55f);
        if (mouse != null)
        {
            if (mouse.rightButton.isPressed)
                orbitYaw = Mathf.Clamp(orbitYaw + mouse.delta.ReadValue().x * .25f, -125f, 55f);
            float scroll = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(scroll) > .1f)
                followDistance = Mathf.Clamp(followDistance - scroll * .013f, 13, 39);
            if (mouse.middleButton.wasPressedThisFrame) { followDistance = 22; orbitYaw = -35; }
        }
        Vector3 focus = feet + Vector3.up * .8f;
        var rotation = Quaternion.Euler(Overview ? 72f : 36f, orbitYaw, 0);
        Camera.transform.SetPositionAndRotation(
            (Overview ? art.overviewCenter : focus) - rotation * Vector3.forward *
                (Overview ? art.overviewDistance : followDistance), rotation);
        foreach (var wall in walls) wall.Probe(Camera.transform.position, focus, .30f);
    }

    internal bool TryPick(Vector2 screen, out Vector3 target)
    {
        target = default;
        if (!visible || Overview || !collider.Raycast(Camera.ScreenPointToRay(screen), out var hit, FarClip))
            return false;
        target = hit.point;
        return true;
    }

    internal static bool TryProject(City grid, Vector3 point, out Vector3 projected)
    {
        projected = point;
        if (grid == null) return true;
        if (float.IsNaN(point.x) || float.IsInfinity(point.x) || float.IsNaN(point.z) || float.IsInfinity(point.z))
            return false;
        float u = (point.x - grid.x) / grid.s, v = (point.z - grid.z) / grid.s;
        if (u < 0 || v < 0 || u >= grid.nx || v >= grid.nz) return false;
        if ((grid.bits[(int)u + (int)v * grid.nx] & 32) == 0) return false;
        projected.y = grid.Y(new V2(point.x, point.z));
        return !float.IsNaN(projected.y) && !float.IsInfinity(projected.y);
    }

    private static Rect MapRect => new Rect(Screen.width - 228, 8, 220, 128);
    internal bool BlocksPointer(Vector2 screen) => visible &&
        (Overview || MapRect.Contains(new Vector2(screen.x, Screen.height - screen.y)));
    internal void DrawMinimap(Vector3 local, bool localVisible, IEnumerable<RemotePlayerView> remotes)
    {
        if (!visible) return;
        Rect frame = MapRect;
        GUI.DrawTexture(frame, minimap);
        Color old = GUI.color;
        if (localVisible) Mark(local, Color.yellow);
        foreach (var peer in remotes)
            if (peer.IsVisualVisible) Mark(peer.VisualPosition, Color.cyan);
        GUI.color = old;
        void Mark(Vector3 point, Color color)
        {
            float u = (point.x - surface.x) / (surface.nx * surface.s);
            float v = (point.z - surface.z) / (surface.nz * surface.s);
            if (!(u >= 0 && u <= 1 && v >= 0 && v <= 1)) return;
            GUI.color = color;
            GUI.DrawTexture(new Rect(frame.x + frame.width * u - 3,
                frame.yMax - frame.height * v - 3, 6, 6), Texture2D.whiteTexture);
        }
    }

    public void Dispose()
    {
        UnityEngine.Object.Destroy(floor);
        UnityEngine.Object.Destroy(mesh);
        UnityEngine.Object.Destroy(ground);
        UnityEngine.Object.Destroy(minimap);
    }
}

