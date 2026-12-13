using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.InputSystem;
using Map = Eternal.Shared.Map;

public sealed class PrototypeWorld : MonoBehaviour
{
    private LocalConnection link;
    private Camera view;
    private SpriteRenderer player;
    private Sprite front, back;
    private Transform floor, pad, marker, shadow;
    private Material turf, rim;
    private Map map;
    private int generation;
    private Vector3 facing = Vector3.back;
    private float yaw, fps;
    private string last;
    private bool testing;

    private static Material Paint(string hex)
    {
        var material = new Material(Resources.Load<Material>("Ground"));
        ColorUtility.TryParseHtmlString("#" + hex, out Color color);
        material.color = color;
        return material;
    }

    private static Transform Shape(PrimitiveType type, Vector3 size, Material paint)
    {
        var obj = GameObject.CreatePrimitive(type);
        obj.transform.localScale = size;
        obj.GetComponent<Renderer>().sharedMaterial = paint;
        obj.GetComponent<Collider>().enabled = false;
        return obj.transform;
    }

    private void Start()
    {
        link = GetComponent<LocalConnection>();
        view = new GameObject("Orbit").AddComponent<Camera>();
        view.orthographic = true;
        view.orthographicSize = 5.8f;
        view.clearFlags = CameraClearFlags.SolidColor;
        view.backgroundColor = new Color(.07f,.095f,.15f);
        turf = Paint("55947A");
        rim = Paint("326253");
        floor = Shape(PrimitiveType.Cube, Vector3.one, turf);
        floor.GetComponent<Collider>().enabled = true;
        var baseTile = Shape(PrimitiveType.Cube, new Vector3(1.015f, 3, 1.015f), rim);
        baseTile.SetParent(floor, false);
        baseTile.localPosition = Vector3.down * 1.52f;
        var seam = Paint("90BDAD");
        for (int i = -4; i <= 4; i++)
        {
            var line = Shape(PrimitiveType.Cube, new Vector3(.001f,.01f,1), seam);
            line.SetParent(floor, false);
            line.localPosition = new Vector3(i * .1f, .501f,0);
            line = Shape(PrimitiveType.Cube, new Vector3(1,.01f,.001f), seam);
            line.SetParent(floor, false);
            line.localPosition = new Vector3(0,.501f,i * .1f);
        }
        pad = Shape(PrimitiveType.Cylinder, new Vector3(1.7f,.014f,1.7f), Paint("FFDA64"));
        var inset = Shape(PrimitiveType.Cylinder, new Vector3(.79f,.45f,.79f), Paint("9A532E"));
        inset.SetParent(pad,false);
        inset.localPosition = Vector3.up;
        shadow = Shape(PrimitiveType.Cylinder, new Vector3(.8f,.012f,.55f), Paint("253743"));
        marker = Shape(PrimitiveType.Cylinder, new Vector3(.35f,.018f,.35f), Paint("FFF8C3"));
        marker.gameObject.SetActive(false);
        front = Traveler.Create(false);
        back = Traveler.Create(true);
        player = new GameObject("Traveler").AddComponent<SpriteRenderer>();
        player.sprite = front;
        testing = Array.IndexOf(Environment.GetCommandLineArgs(),"--world-test") >= 0;
        SetVisible(false);
    }

    private void SetVisible(bool value)
    {
        player.enabled = value;
        foreach (var item in new[]{floor,pad,shadow}) item.gameObject.SetActive(value);
        marker.gameObject.SetActive(false);
    }

    private void Apply(string state)
    {
        if (state == last) return;
        last = state;
        if (state == null) { map = null; SetVisible(false); return; }
        var fields = state.Split(' ');
        var next = Map.All[fields[1]];
        int seq = int.Parse(fields[2],CultureInfo.InvariantCulture);
        var point = new Vector3(float.Parse(fields[3],CultureInfo.InvariantCulture),0,
                                float.Parse(fields[4],CultureInfo.InvariantCulture));
        if (next != map || seq != generation)
        {
            map = next;
            generation = seq;
            SetVisible(true);
            floor.localScale = new Vector3(map.Limits.X*2,.18f,map.Limits.Y*2);
            floor.position = Vector3.down * .09f;
            turf.color = map.Id == "Map_A" ? new Color(.28f,.59f,.47f) : new Color(.36f,.48f,.76f);
            rim.color = turf.color * .55f;
            pad.position = new Vector3(map.Gate.X,.02f,map.Gate.Y);
            Physics.SyncTransforms();
            Debug.Log("World " + state);
        }
        else if (point != player.transform.position) facing = (point-player.transform.position).normalized;
        player.transform.position = point;
        shadow.position = point;
        if (Vector3.Distance(point,marker.position)<.12f) marker.gameObject.SetActive(false);
    }

    private void Orbit(float angle)
    {
        yaw = Mathf.Clamp(angle,-90,90);
        var rotation = Quaternion.Euler(36,35+yaw,0);
        view.transform.SetPositionAndRotation(player.transform.position-rotation*Vector3.forward*18,rotation);
        player.transform.rotation = rotation;
        player.flipX = Vector3.Dot(facing,view.transform.right)<0;
        player.sprite = Vector3.Dot(facing,view.transform.forward)>.2f ? back : front;
    }

    private bool SelectGround(Vector2 screen)
    {
        if (!floor.GetComponent<Collider>().Raycast(view.ScreenPointToRay(screen),out var hit,100) ||
            hit.normal.y < .9f) return false;
        link.Walk(map.Id,generation,hit.point);
        marker.position = hit.point;
        marker.gameObject.SetActive(true);
        return true;
    }

    private void Update()
    {
        fps = Mathf.Lerp(fps,1/Mathf.Max(Time.unscaledDeltaTime,.001f),.1f);
        Apply(link.Snapshot);
        if (map == null) return;
        var keyboard = Keyboard.current;
        float turn = keyboard == null ? 0 : (keyboard.eKey.isPressed ? 1 : 0)-(keyboard.qKey.isPressed ? 1 : 0);
        Orbit(yaw + turn*100*Time.deltaTime);
        var mouse = Mouse.current;
        if (mouse != null && mouse.leftButton.wasPressedThisFrame)
        {
            Vector2 screen = mouse.position.ReadValue();
            if (screen.x > 320 || screen.y < Screen.height-102) SelectGround(screen);
        }
        if (testing) Exercise();
    }

    private int requested = -1;
    private float waitUntil;
    private void Exercise()
    {
        if (requested == generation || Time.time < waitUntil) return;
        if (generation == 20)
        {
            Debug.Log("WORLD PASS " + link.Status + " transfers=20 sprites=" + FindObjectsByType<SpriteRenderer>().Length);
            Application.Quit();
            return;
        }
        Vector3 before = player.transform.position;
        Orbit(-90);
        Vector3 start = view.transform.position - before;
        Orbit(90);
        Vector3 end = view.transform.position - before;
        start.y = end.y = 0;
        if (Vector3.Angle(start,end) < 179.9f || before != player.transform.position) throw new InvalidOperationException("Orbit");
        Orbit(generation%2 == 0 ? -90 : 90);
        var screen = view.WorldToScreenPoint(pad.position - Vector3.up*.02f);
        if (!SelectGround(screen)) throw new InvalidOperationException("Ground ray");
        if (generation < 2) StartCoroutine(Capture(generation));
        requested = generation;
        waitUntil = Time.time + .9f;
        Debug.Log("Orbit 180 ray " + marker.position);
    }

    private System.Collections.IEnumerator Capture(int step)
    {
        var target = RenderTexture.GetTemporary(Screen.width, Screen.height, 24);
        var previous = RenderTexture.active;
        view.targetTexture = target;
        yield return new WaitForEndOfFrame();
        RenderTexture.active = target;
        var image = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
        image.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
        image.Apply();
        view.targetTexture = null;
        RenderTexture.active = previous;
        RenderTexture.ReleaseTemporary(target);
        var folder = System.IO.Path.GetDirectoryName(Application.dataPath);
        string file = $"map-{System.Diagnostics.Process.GetCurrentProcess().Id}-{step}.png";
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, file), image.EncodeToPNG());
        Destroy(image);
    }

    private void OnGUI()
    {
        var status = link.Status;
        if (status.StartsWith("Connected ")) status = status.Substring(0,18);
        GUI.Box(new Rect(12,12,304,86),"");
        GUI.Label(new Rect(22,16,290,22), $"{status}    {fps:F0} FPS");
        if (map != null)
        {
            Vector3 pos = player.transform.position;
            GUI.Label(new Rect(22,40,280,22), $"{map.Id}    X {pos.x:F2}    Z {pos.z:F2}");
            var gate = view.WorldToScreenPoint(pad.position);
            GUI.Box(new Rect(gate.x-40,Screen.height-gate.y-48,80,24),map.Destination);
        }
        if (GUI.Button(new Rect(210,37,98,24),link.Online?"Disconnect":"Reconnect")) link.Toggle();
        GUI.Label(new Rect(22,66,290,22),"Click ground / gold gate     Q / E  Orbit");
    }
}
