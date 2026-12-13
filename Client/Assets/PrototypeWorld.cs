using System;
using System.Collections.Generic;
using System.Globalization;
using Eternal.Shared;
using UnityEngine;
using UnityEngine.InputSystem;
using Map = Eternal.Shared.Map;

public sealed class PrototypeWorld : MonoBehaviour
{
    private const float LocalSmoothingRate = 22f;
    private const float LocalMaxExtrapolationSeconds = 0.12f;
    private const float LocalSnapDistance = 2.5f;

    private LocalConnection link;
    private Camera view;
    private SpriteRenderer player;
    private Sprite[] frontPalettes, backPalettes;
    private Transform floor, pad, marker, shadow, localRing;
    private Material turf, rim, shadowMat;
    private Map map;
    private int generation = -1;
    private int localEntityId;
    private string localTag = string.Empty;
    private Vector3 localServerPos, localServerTarget;
    private bool localMoving;
    private float localLastUpdateTime;
    private Vector3 facing = Vector3.back;
    private float yaw, fps;
    private bool worldTesting;
    private bool mpTesting;
    private string mpRole = string.Empty;

    private readonly Dictionary<int, RemotePlayerView> remotes = new Dictionary<int, RemotePlayerView>();
    private bool inSnapshot;
    private string snapshotMapId;
    private int snapshotGen;
    private readonly Dictionary<int, EntitySnapshot> stagedSnapshot = new Dictionary<int, EntitySnapshot>();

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
        view.backgroundColor = new Color(.07f, .095f, .15f);

        turf = Paint("55947A");
        rim = Paint("326253");
        shadowMat = Paint("253743");

        floor = Shape(PrimitiveType.Cube, Vector3.one, turf);
        floor.GetComponent<Collider>().enabled = true;
        var baseTile = Shape(PrimitiveType.Cube, new Vector3(1.015f, 3, 1.015f), rim);
        baseTile.SetParent(floor, false);
        baseTile.localPosition = Vector3.down * 1.52f;
        var seam = Paint("90BDAD");
        for (int i = -4; i <= 4; i++)
        {
            var line = Shape(PrimitiveType.Cube, new Vector3(.001f, .01f, 1), seam);
            line.SetParent(floor, false);
            line.localPosition = new Vector3(i * .1f, .501f, 0);
            line = Shape(PrimitiveType.Cube, new Vector3(1, .01f, .001f), seam);
            line.SetParent(floor, false);
            line.localPosition = new Vector3(0, .501f, i * .1f);
        }

        pad = Shape(PrimitiveType.Cylinder, new Vector3(1.7f, .014f, 1.7f), Paint("FFDA64"));
        var inset = Shape(PrimitiveType.Cylinder, new Vector3(.79f, .45f, .79f), Paint("9A532E"));
        inset.SetParent(pad, false);
        inset.localPosition = Vector3.up;

        shadow = Shape(PrimitiveType.Cylinder, new Vector3(.8f, .012f, .55f), shadowMat);
        localRing = Shape(PrimitiveType.Cylinder, new Vector3(1.02f, .006f, .76f), Paint("FFF3B0"));
        marker = Shape(PrimitiveType.Cylinder, new Vector3(.35f, .018f, .35f), Paint("FFF8C3"));
        marker.gameObject.SetActive(false);

        frontPalettes = new Sprite[Traveler.PaletteCount];
        backPalettes = new Sprite[Traveler.PaletteCount];
        for (int i = 0; i < Traveler.PaletteCount; i++)
        {
            frontPalettes[i] = Traveler.Create(false, i);
            backPalettes[i] = Traveler.Create(true, i);
        }

        player = new GameObject("Traveler").AddComponent<SpriteRenderer>();
        player.sprite = frontPalettes[0];

        var args = Environment.GetCommandLineArgs();
        worldTesting = Array.IndexOf(args, "--world-test") >= 0;
        mpTesting = Array.IndexOf(args, "--mp-test") >= 0;
        int roleIdx = Array.IndexOf(args, "--mp-role");
        if (roleIdx >= 0 && roleIdx + 1 < args.Length)
            mpRole = args[roleIdx + 1];

        SetVisible(false);
    }

    private void OnDestroy() => ClearRemotes();

    private void SetVisible(bool value)
    {
        player.enabled = value;
        foreach (var item in new[] { floor, pad, shadow, localRing }) item.gameObject.SetActive(value);
        marker.gameObject.SetActive(false);
    }

    private void ClearRemotes()
    {
        foreach (var remote in remotes.Values)
            remote.Dispose();
        remotes.Clear();
        inSnapshot = false;
        stagedSnapshot.Clear();
    }

    private void SwitchMap(Map next, int seq, Vector3 arrival)
    {
        ClearRemotes();
        map = next;
        generation = seq;
        localServerPos = arrival;
        localServerTarget = arrival;
        localMoving = false;
        localLastUpdateTime = Time.unscaledTime;

        SetVisible(true);
        floor.localScale = new Vector3(map.Limits.X * 2, .18f, map.Limits.Y * 2);
        floor.position = Vector3.down * .09f;
        turf.color = map.Id == "Map_A" ? new Color(.28f, .59f, .47f) : new Color(.36f, .48f, .76f);
        rim.color = turf.color * .55f;
        pad.position = new Vector3(map.Gate.X, .02f, map.Gate.Y);
        player.transform.position = arrival;
        shadow.position = arrival;
        localRing.position = arrival;
        Physics.SyncTransforms();

        Debug.Log("World " + WorldProtocol.FormatPos(map.Id, generation, arrival.x, arrival.z));
    }

    private void DrainNetworkEvents()
    {
        while (link.TryDequeueEvent(out var evt))
        {
            switch (evt.Kind)
            {
                case NetworkEventKind.Disconnected:
                    ClearRemotes();
                    map = null;
                    generation = -1;
                    localEntityId = 0;
                    localTag = string.Empty;
                    SetVisible(false);
                    break;

                case NetworkEventKind.MapChange:
                    HandleMapChange(evt.MapChange);
                    break;

                case NetworkEventKind.Self:
                    HandleSelf(evt.Entity);
                    break;

                case NetworkEventKind.SnapBegin:
                    inSnapshot = true;
                    snapshotMapId = evt.SnapHeader.MapId;
                    snapshotGen = evt.SnapHeader.Generation;
                    stagedSnapshot.Clear();
                    break;

                case NetworkEventKind.Spawn:
                    HandleSpawn(evt.Entity);
                    break;

                case NetworkEventKind.SnapEnd:
                    HandleSnapEnd(evt.SnapHeader);
                    break;

                case NetworkEventKind.Update:
                    HandleRemoteUpdate(evt.Entity);
                    break;

                case NetworkEventKind.Despawn:
                    HandleDespawn(evt.Despawn);
                    break;

                case NetworkEventKind.LegacyPos:
                    HandleLegacyPos(evt.RawLine);
                    break;
            }
        }
    }

    private void HandleMapChange(MapChangeNotice notice)
    {
        localEntityId = notice.EntityId;
        var next = Map.All[notice.MapId];
        var arrival = new Vector3(notice.X, 0f, notice.Z);
        if (next != map || notice.Generation != generation)
            SwitchMap(next, notice.Generation, arrival);
    }

    private void HandleSelf(EntitySnapshot state)
    {
        localEntityId = state.EntityId;
        localTag = state.Tag;
        var next = Map.All[state.MapId];
        var point = new Vector3(state.X, 0f, state.Z);
        var target = new Vector3(state.TargetX, 0f, state.TargetZ);

        if (next != map || state.Generation != generation)
        {
            SwitchMap(next, state.Generation, point);
        }
        else
        {
            Vector3 dir = state.Moving ? (target - point) : (point - localServerPos);
            if (dir.sqrMagnitude > 0.0001f) facing = dir.normalized;
        }

        localServerPos = point;
        localServerTarget = target;
        localMoving = state.Moving;
        localLastUpdateTime = Time.unscaledTime;

        if (!localMoving && Vector3.Distance(point, marker.position) < .15f)
            marker.gameObject.SetActive(false);
    }

    private void HandleLegacyPos(string state)
    {
        var fields = state.Split(' ');
        var next = Map.All[fields[1]];
        int seq = int.Parse(fields[2], CultureInfo.InvariantCulture);
        var point = new Vector3(
            float.Parse(fields[3], CultureInfo.InvariantCulture),
            0f,
            float.Parse(fields[4], CultureInfo.InvariantCulture));
        if (next != map || seq != generation)
            SwitchMap(next, seq, point);
        else if (point != localServerPos)
            facing = (point - localServerPos).normalized;
        localServerPos = localServerTarget = point;
        localMoving = false;
        localLastUpdateTime = Time.unscaledTime;
        player.transform.position = point;
        shadow.position = point;
    }

    private void HandleSpawn(EntitySnapshot state)
    {
        if (state.EntityId == localEntityId) return;

        if (inSnapshot)
        {
            if (state.MapId == snapshotMapId)
                stagedSnapshot[state.EntityId] = state;
            return;
        }

        if (map == null || state.MapId != map.Id) return;
        UpsertRemote(state, logEvent: true);
    }

    private void HandleSnapEnd(SnapshotHeader header)
    {
        bool match = inSnapshot && map != null && header.MapId == map.Id && header.Generation == generation;
        inSnapshot = false;
        if (!match)
        {
            stagedSnapshot.Clear();
            return;
        }

        // Purge any stale remote entities not present in the authoritative snapshot.
        var toRemove = new List<int>();
        foreach (int existingId in remotes.Keys)
        {
            if (!stagedSnapshot.ContainsKey(existingId))
                toRemove.Add(existingId);
        }
        foreach (int id in toRemove)
        {
            remotes[id].Dispose();
            remotes.Remove(id);
        }

        foreach (var entry in stagedSnapshot.Values)
            UpsertRemote(entry, logEvent: true);

        stagedSnapshot.Clear();
        Debug.Log($"MP SNAPSHOT {map.Id} {generation} remotes={remotes.Count}");
    }

    private void UpsertRemote(EntitySnapshot state, bool logEvent)
    {
        if (remotes.TryGetValue(state.EntityId, out var existing))
        {
            existing.ApplyState(state);
            return;
        }
        int palette = Traveler.PaletteForEntity(state.EntityId);
        var created = new RemotePlayerView(state, frontPalettes[palette], shadowMat);
        remotes[state.EntityId] = created;
        if (logEvent)
            Debug.Log($"MP REMOTE_SPAWN {state.EntityId} {state.Tag} {state.MapId} palette={palette} remotes={remotes.Count}");
    }

    private void HandleRemoteUpdate(EntitySnapshot state)
    {
        if (state.EntityId == localEntityId || map == null || state.MapId != map.Id)
            return;
        if (remotes.TryGetValue(state.EntityId, out var remote))
        {
            remote.ApplyState(state);
            return;
        }
        // Self-heal if an update arrives for an entity missing locally.
        link.RequestSnapshot();
    }

    private void HandleDespawn(DespawnNotice notice)
    {
        if (inSnapshot)
            stagedSnapshot.Remove(notice.EntityId);

        if (remotes.TryGetValue(notice.EntityId, out var remote))
        {
            remote.Dispose();
            remotes.Remove(notice.EntityId);
            Debug.Log($"MP REMOTE_DESPAWN {notice.EntityId} {notice.MapId} {notice.Reason} remotes={remotes.Count}");
        }
    }

    private void StepLocalVisual(float dt)
    {
        Vector3 estimated = localServerPos;
        if (localMoving)
        {
            float extrap = Mathf.Clamp(Time.unscaledTime - localLastUpdateTime, 0f, LocalMaxExtrapolationSeconds);
            estimated = Vector3.MoveTowards(localServerPos, localServerTarget, Protocol.MoveSpeed * extrap);
        }

        Vector3 current = player.transform.position;
        Vector3 next;
        float error = Vector3.Distance(current, estimated);
        if (error > LocalSnapDistance)
        {
            next = estimated;
        }
        else if (!localMoving && error < 0.004f)
        {
            next = localServerPos;
        }
        else
        {
            float alpha = 1f - Mathf.Exp(-LocalSmoothingRate * Mathf.Max(dt, 0f));
            next = Vector3.Lerp(current, estimated, alpha);
        }

        player.transform.position = next;
        shadow.position = next;
        localRing.position = next;
        if (Vector3.Distance(next, marker.position) < .15f)
            marker.gameObject.SetActive(false);
    }

    private void Orbit(float angle)
    {
        yaw = Mathf.Clamp(angle, -90, 90);
        var rotation = Quaternion.Euler(36, 35 + yaw, 0);
        view.transform.SetPositionAndRotation(player.transform.position - rotation * Vector3.forward * 18, rotation);
        player.transform.rotation = rotation;
        player.flipX = Vector3.Dot(facing, view.transform.right) < 0;
        int palette = Traveler.PaletteForEntity(localEntityId);
        player.sprite = Vector3.Dot(facing, view.transform.forward) > .2f ? backPalettes[palette] : frontPalettes[palette];
    }

    private bool SelectGround(Vector2 screen)
    {
        if (!floor.GetComponent<Collider>().Raycast(view.ScreenPointToRay(screen), out var hit, 100) ||
            hit.normal.y < .9f) return false;
        link.Walk(map.Id, generation, hit.point);
        marker.position = hit.point;
        marker.gameObject.SetActive(true);
        return true;
    }

    private int CountLocalSprites()
    {
        int count = 0;
        foreach (var sr in FindObjectsByType<SpriteRenderer>())
        {
            if (sr.gameObject.name == "Traveler") count++;
        }
        return count;
    }

    private void Update()
    {
        fps = Mathf.Lerp(fps, 1 / Mathf.Max(Time.unscaledDeltaTime, .001f), .1f);
        DrainNetworkEvents();

        if (map == null)
        {
            if (mpTesting) ExerciseMultiplayer();
            return;
        }

        StepLocalVisual(Time.deltaTime);

        var keyboard = Keyboard.current;
        float turn = keyboard == null ? 0 : (keyboard.eKey.isPressed ? 1 : 0) - (keyboard.qKey.isPressed ? 1 : 0);
        Orbit(yaw + turn * 100 * Time.deltaTime);

        foreach (var remote in remotes.Values)
            remote.TickVisual(Time.deltaTime, view, frontPalettes[remote.PaletteIndex], backPalettes[remote.PaletteIndex]);

        var mouse = Mouse.current;
        if (mouse != null && mouse.leftButton.wasPressedThisFrame)
        {
            Vector2 screen = mouse.position.ReadValue();
            if (screen.x > 336 || screen.y < Screen.height - 106) SelectGround(screen);
        }

        if (worldTesting) Exercise();
        if (mpTesting) ExerciseMultiplayer();
    }

    private int requested = -1;
    private float waitUntil;
    private void Exercise()
    {
        if (requested == generation || Time.time < waitUntil) return;
        if (generation == 20)
        {
            int localSprites = CountLocalSprites();
            Debug.Log($"WORLD PASS {link.Status} transfers=20 sprites={localSprites} remotes={remotes.Count}");
            Application.Quit();
            return;
        }
        Vector3 before = player.transform.position;
        Orbit(-90);
        Vector3 start = view.transform.position - before;
        Orbit(90);
        Vector3 end = view.transform.position - before;
        start.y = end.y = 0;
        if (Vector3.Angle(start, end) < 179.9f || before != player.transform.position)
            throw new InvalidOperationException("Orbit");
        Orbit(generation % 2 == 0 ? -90 : 90);
        var screen = view.WorldToScreenPoint(pad.position - Vector3.up * .02f);
        if (!SelectGround(screen)) throw new InvalidOperationException("Ground ray");
        if (generation < 2) StartCoroutine(Capture(generation));
        requested = generation;
        waitUntil = Time.time + .9f;
        Debug.Log("Orbit 180 ray " + marker.position);
    }

    // Automated live two-client Unity multiplayer verification (--mp-test --mp-role A|B).
    private int mpStage;
    private int mpPeerId;
    private float mpStageTime;
    private void ExerciseMultiplayer()
    {
        if (mpRole == "A") ExerciseRoleA();
        else if (mpRole == "B") ExerciseRoleB();
    }

    private RemotePlayerView FirstRemote()
    {
        foreach (var r in remotes.Values) return r;
        return null;
    }

    private void ExerciseRoleA()
    {
        switch (mpStage)
        {
            case 0: // Wait for B to appear in Map_A.
                if (map == null || map.Id != "Map_A" || remotes.Count != 1) return;
                mpPeerId = FirstRemote().EntityId;
                Debug.Log($"MP_TEST A_SEES_B_MAP_A self={localEntityId} selfPalette={Traveler.PaletteForEntity(localEntityId)} peer={mpPeerId} peerPalette={FirstRemote().PaletteIndex} localSprites={CountLocalSprites()} totalSprites={FindObjectsByType<SpriteRenderer>().Length}");
                link.Walk("Map_A", generation, new Vector3(-2.5f, 0f, 2.0f));
                mpStage = 1;
                mpStageTime = Time.time;
                break;

            case 1: // Wait for B to walk and be visibly interpolated in Map_A.
                if (remotes.TryGetValue(mpPeerId, out var peerInA) && peerInA.TotalVisualTravel > 1.2f && Time.time - mpStageTime > 1.2f)
                {
                    Debug.Log($"MP_TEST A_OBSERVED_B_MOVE peer={mpPeerId} travel={peerInA.TotalVisualTravel:F2}");
                    link.Walk("Map_A", generation, new Vector3(map.Gate.X, 0f, map.Gate.Y));
                    mpStage = 2;
                }
                break;

            case 2: // Wait to arrive in Map_B alone (remotes == 0), then wait for B to follow into Map_B.
                if (map != null && map.Id == "Map_B" && generation == 1)
                {
                    if (remotes.Count == 0)
                    {
                        Debug.Log($"MP_TEST A_IN_MAP_B_ISOLATED remotes=0 totalSprites={FindObjectsByType<SpriteRenderer>().Length}");
                        mpStage = 3;
                    }
                    else if (remotes.ContainsKey(mpPeerId))
                    {
                        Debug.Log($"MP_TEST A_SEES_B_MAP_B peer={mpPeerId} remotes={remotes.Count} totalSprites={FindObjectsByType<SpriteRenderer>().Length}");
                        link.Walk("Map_B", generation, new Vector3(map.Gate.X, 0f, map.Gate.Y));
                        mpStage = 4;
                    }
                }
                break;

            case 3: // Wait for B to enter Map_B.
                if (map != null && map.Id == "Map_B" && remotes.ContainsKey(mpPeerId))
                {
                    Debug.Log($"MP_TEST A_SEES_B_MAP_B peer={mpPeerId} remotes={remotes.Count} totalSprites={FindObjectsByType<SpriteRenderer>().Length}");
                    link.Walk("Map_B", generation, new Vector3(map.Gate.X, 0f, map.Gate.Y));
                    mpStage = 4;
                }
                break;

            case 4: // Return to Map_A and wait for B to return too.
                if (map != null && map.Id == "Map_A" && generation == 2 && remotes.ContainsKey(mpPeerId))
                {
                    Debug.Log($"MP_TEST A_REUNITED_MAP_A peer={mpPeerId} remotes={remotes.Count} localSprites={CountLocalSprites()}");
                    mpStage = 5;
                }
                break;

            case 5: // Wait for B to disconnect (peer disappears).
                if (remotes.Count == 0)
                {
                    Debug.Log($"MP_TEST A_OBSERVED_B_DISCONNECT remotes=0 totalSprites={FindObjectsByType<SpriteRenderer>().Length}");
                    mpStage = 6;
                }
                break;

            case 6: // Wait for B to reconnect with a fresh EntityId > mpPeerId.
                var rejoined = FirstRemote();
                if (rejoined != null && rejoined.EntityId > mpPeerId && remotes.Count == 1)
                {
                    Debug.Log($"MP PASS role=A entity={localEntityId} oldPeer={mpPeerId} newPeer={rejoined.EntityId} localSprites={CountLocalSprites()} remotes={remotes.Count}");
                    mpStage = 7;
                    Application.Quit();
                }
                break;
        }
    }

    private void ExerciseRoleB()
    {
        switch (mpStage)
        {
            case 0: // Wait for A in Map_A and start walking once A is visible.
                if (map == null || map.Id != "Map_A" || remotes.Count != 1) return;
                mpPeerId = FirstRemote().EntityId;
                Debug.Log($"MP_TEST B_SEES_A_MAP_A self={localEntityId} selfPalette={Traveler.PaletteForEntity(localEntityId)} peer={mpPeerId} peerPalette={FirstRemote().PaletteIndex} localSprites={CountLocalSprites()} totalSprites={FindObjectsByType<SpriteRenderer>().Length}");
                link.Walk("Map_A", generation, new Vector3(1.5f, 0f, -2.5f));
                mpStage = 1;
                break;

            case 1: // Observe A walking in Map_A and then disappearing when A crosses to Map_B.
                if (remotes.TryGetValue(mpPeerId, out var peerA) && peerA.TotalVisualTravel > 1.2f)
                {
                    Debug.Log($"MP_TEST B_OBSERVED_A_MOVE peer={mpPeerId} travel={peerA.TotalVisualTravel:F2}");
                    mpStage = 2;
                }
                break;

            case 2: // Wait for A to leave Map_A -> remotes == 0, then follow A into Map_B.
                if (remotes.Count == 0)
                {
                    Debug.Log($"MP_TEST B_OBSERVED_A_LEFT_MAP_A remotes=0 totalSprites={FindObjectsByType<SpriteRenderer>().Length}");
                    link.Walk("Map_A", generation, new Vector3(map.Gate.X, 0f, map.Gate.Y));
                    mpStage = 3;
                }
                break;

            case 3: // Arrive in Map_B and see A again.
                if (map != null && map.Id == "Map_B" && generation == 1 && remotes.ContainsKey(mpPeerId))
                {
                    Debug.Log($"MP_TEST B_SEES_A_MAP_B peer={mpPeerId} remotes={remotes.Count} totalSprites={FindObjectsByType<SpriteRenderer>().Length}");
                    mpStageTime = Time.time;
                    mpStage = 4;
                }
                break;

            case 4: // Give A a moment to see B in Map_B, then return to Map_A.
                if (Time.time - mpStageTime > 0.4f)
                {
                    link.Walk("Map_B", generation, new Vector3(map.Gate.X, 0f, map.Gate.Y));
                    mpStage = 5;
                }
                break;

            case 5: // Back in Map_A seeing A -> wait briefly then disconnect cleanly.
                if (map != null && map.Id == "Map_A" && generation == 2 && remotes.ContainsKey(mpPeerId))
                {
                    Debug.Log($"MP_TEST B_REUNITED_MAP_A peer={mpPeerId} remotes={remotes.Count} localSprites={CountLocalSprites()}");
                    mpStageTime = Time.time;
                    mpStage = 6;
                }
                break;

            case 6: // Trigger clean Disconnect.
                if (Time.time - mpStageTime > 0.5f)
                {
                    mpPeerId = localEntityId; // Remember B's previous EntityId to verify fresh ID on reconnect.
                    link.Toggle();
                    mpStage = 7;
                }
                break;

            case 7: // Wait until actually disconnected (map == null), then Reconnect.
                if (map == null && link.Status.StartsWith("Disconnected ", StringComparison.Ordinal))
                {
                    Debug.Log("MP_TEST B_DISCONNECTED_CLEAN");
                    mpStageTime = Time.time;
                    mpStage = 8;
                }
                break;

            case 8: // Trigger Reconnect after short pause.
                if (Time.time - mpStageTime > 0.4f)
                {
                    link.Toggle();
                    mpStage = 9;
                }
                break;

            case 9: // Verify fresh EntityId > previous, Map_A gen 0, and peer visible.
                if (map != null && map.Id == "Map_A" && generation == 0 && localEntityId > mpPeerId && remotes.Count == 1)
                {
                    Debug.Log($"MP PASS role=B oldEntity={mpPeerId} newEntity={localEntityId} localSprites={CountLocalSprites()} remotes={remotes.Count}");
                    mpStage = 10;
                    mpStageTime = Time.time;
                }
                break;

            case 10: // Stay online briefly so A finishes verifying B's respawn, then exit cleanly.
                if (Time.time - mpStageTime > 0.8f)
                {
                    mpStage = 11;
                    Application.Quit();
                }
                break;
        }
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

    private void DrawNameplate(Vector3 worldPos, string text)
    {
        var screen = view.WorldToScreenPoint(worldPos + Vector3.up * 1.75f);
        if (screen.z <= 0f) return;
        float width = Mathf.Max(74f, text.Length * 8.2f + 14f);
        GUI.Box(new Rect(screen.x - width * 0.5f, Screen.height - screen.y - 22f, width, 22f), text);
    }

    private void OnGUI()
    {
        var status = link.Status;
        if (status.StartsWith("Connected ", StringComparison.Ordinal))
            status = string.IsNullOrEmpty(localTag) ? status.Substring(0, 18) : $"Connected {localTag}";

        GUI.Box(new Rect(12, 12, 320, 90), "");
        GUI.Label(new Rect(22, 16, 304, 22), $"{status}    {fps:F0} FPS");
        if (map != null)
        {
            Vector3 pos = player.transform.position;
            GUI.Label(new Rect(22, 40, 200, 22), $"{map.Id}  X {pos.x:F2}  Z {pos.z:F2}");
            GUI.Label(new Rect(22, 60, 200, 20), $"Peers in map: {remotes.Count}");

            var gate = view.WorldToScreenPoint(pad.position);
            if (gate.z > 0f)
                GUI.Box(new Rect(gate.x - 40, Screen.height - gate.y - 48, 80, 24), map.Destination);

            if (!string.IsNullOrEmpty(localTag))
                DrawNameplate(player.transform.position, $"You [{localTag}]");

            foreach (var remote in remotes.Values)
                DrawNameplate(remote.VisualPosition, remote.Tag);
        }

        if (GUI.Button(new Rect(226, 37, 98, 24), link.Online ? "Disconnect" : "Reconnect"))
            link.Toggle();
        GUI.Label(new Rect(22, 78, 304, 20), "Click ground / gold gate     Q / E  Orbit");
    }
}
