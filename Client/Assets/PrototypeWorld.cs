using System;
using System.Collections.Generic;
using System.Globalization;
using Eternal.Shared;
using UnityEngine;
using UnityEngine.InputSystem;
using Map = Eternal.Shared.Map;

public enum ClientScreenState
{
    Disconnected,
    Login,
    CharacterSelect,
    InWorld
}

public sealed class PrototypeWorld : MonoBehaviour
{
    private const float LocalSmoothingRate = 22f;
    private const float LocalMaxExtrapolationSeconds = 0.12f;
    private const float LocalSnapDistance = 2.5f;

    private LocalConnection link;
    private Camera view;
    private RedweirGameplayPresentation redweir;
    private readonly Queue<Vector3> cityLegs = new();
    private Vector3 cityWaypoint;
    private bool cityPoseValid = true;
    private bool CityMode => redweir != null && map?.Network != null && redweir.IsSurface(map.Network);
    private SpriteRenderer player;
    private AdventureActor adventure;
    private int lastPaletteEntity = -1;
    private Sprite[] monsterFrontPalettes, monsterBackPalettes;
    private Dictionary<string, Sprite> lootSprites;
    private Transform floor, pad, marker, shadow, localRing, targetRing;
    private Material turf, rim, shadowMat;
    private Texture2D barPixel;
    private Map map;
    private int generation = -1;
    private int localEntityId;
    private string localCharacterId = string.Empty;
    private string localTag = string.Empty;
    private CharacterStatsSnapshot localStats;
    private ProgressNotice experience;
    private string expFeedback;
    private float expFeedbackUntil;
    private float levelGlowUntil;
    private int levelGlowLevel;
    private bool expTesting;
    private bool expUiObserved;
    private Vector3 localServerPos, localServerTarget;
    private bool localMoving;
    private float localLastUpdateTime;
    private Vector3 facing = Vector3.back;
    private float yaw, fps;

    // Phase 006 lobby & auth UI state
    private ClientScreenState screenState = ClientScreenState.Disconnected;
    private readonly AuthLobbyUI lobbyUi = new AuthLobbyUI();
    private AuthIdentity authAccount;
    private readonly List<CharacterSummary> characters = new List<CharacterSummary>();
    private readonly List<CharacterSummary> stagedCharacters = new List<CharacterSummary>();
    private int maxCharacterSlots = AccountProtocol.DefaultMaxCharacterSlots;
    private string selectedCharacterId = string.Empty;
    private string uiFeedback = string.Empty;

    // Automated test mode flags
    private bool worldTesting;
    private bool mpTesting;
    private string mpRole = string.Empty;
    private bool authTesting;
    private string authTestUser = string.Empty;
    private string authTestPass = string.Empty;
    private string authTestChar = string.Empty;
    private string authTestMode = string.Empty;
    private bool monsterTesting;
    private bool combatTesting;
    private bool lootTesting;
    private bool invTesting;

    // Phase 007-F inventory & pickup state
    private readonly InventoryUI inventoryUi = new InventoryUI();
    private readonly LootCursor lootCursor = new LootCursor();
    private Font thaiOsFont;
    private GUIStyle thaiFloatStyle;
    private GUIStyle thaiBannerStyle;
    private readonly Dictionary<int, InventorySlotSnapshot> inventorySlots = new Dictionary<int, InventorySlotSnapshot>();
    private readonly Dictionary<int, InventorySlotSnapshot> stagedInventorySlots = new Dictionary<int, InventorySlotSnapshot>();
    private bool inInventorySnapshot;
    private string inventorySnapshotCharId = string.Empty;
    private int inventoryCapacity = InventoryConstants.DefaultCapacity;
    private long inventoryRevision;
    private string pendingPickupLootId = string.Empty;
    private string pendingPickupReqId = string.Empty;
    private int nextPickupReqSeq;
    private string pickupFeedback = string.Empty;
    private float pickupFeedbackUntil;
    private int observedPickupOkCount;
    private int observedPickupErrCount;

    // Phase 007-C combat visual & state tracking
    private bool localDead;
    private int localTargetMonsterId;
    private int localTargetMonsterGen;
    private float localHitFlash;
    private float localAttackPulse;
    private string combatStatusBanner = string.Empty;
    private float combatBannerTimer;
    private readonly HashSet<long> seenCombatEvents = new HashSet<long>();
    private readonly List<FloatingDamageText> floatingTexts = new List<FloatingDamageText>();
    private int observedDamageEvents;
    private int observedDeathEvents;
    private int observedDuplicateEvents;

    private struct FloatingDamageText
    {
        public Vector3 WorldPos;
        public string Text;
        public Color Color;
        public float Age;
        public float Lifetime;
    }

    private readonly Dictionary<int, RemotePlayerView> remotes = new Dictionary<int, RemotePlayerView>();
    private readonly Dictionary<int, MonsterView> monsters = new Dictionary<int, MonsterView>();
    private readonly Dictionary<string, LootView> worldLoot = new Dictionary<string, LootView>(StringComparer.Ordinal);
    private bool inSnapshot;
    private string snapshotMapId;
    private int snapshotGen;
    private readonly Dictionary<int, EntitySnapshot> stagedSnapshot = new Dictionary<int, EntitySnapshot>();
    private readonly Dictionary<int, MonsterSnapshot> stagedMonsters = new Dictionary<int, MonsterSnapshot>();
    private readonly Dictionary<string, WorldLootSnapshot> stagedLoot = new Dictionary<string, WorldLootSnapshot>(StringComparer.Ordinal);
    private readonly Dictionary<string, long> dismissedLootSeq = new Dictionary<string, long>(StringComparer.Ordinal);
    private int observedLootSpawns;
    private int observedLootPublics;
    private int observedLootDespawns;
    private int maxObservedLootCount;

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

    private static string ArgValue(string[] args, string key)
    {
        int i = Array.IndexOf(args, key);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : string.Empty;
    }

    private void Start()
    {
        link = GetComponent<LocalConnection>();
        if (RedweirGameplayPresentation.Requested)
        {
            redweir = new RedweirGameplayPresentation();
            view = redweir.Camera;
        }
        else
        {
            view = new GameObject("Orbit").AddComponent<Camera>();
            view.orthographic = true;
            view.orthographicSize = 5.8f;
            view.clearFlags = CameraClearFlags.SolidColor;
            view.backgroundColor = new Color(.07f, .095f, .15f);
        }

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
        targetRing = Shape(PrimitiveType.Cylinder, new Vector3(1.12f, .008f, .86f), Paint("FF4B4B"));
        targetRing.gameObject.SetActive(false);
        marker = Shape(PrimitiveType.Cylinder, new Vector3(.35f, .018f, .35f), Paint("FFF8C3"));
        marker.gameObject.SetActive(false);

        barPixel = new Texture2D(1, 1, TextureFormat.RGBA32, false);
        barPixel.SetPixel(0, 0, Color.white);
        barPixel.Apply();

        monsterFrontPalettes = new Sprite[MonsterSprite.PaletteCount];
        monsterBackPalettes = new Sprite[MonsterSprite.PaletteCount];
        for (int i = 0; i < MonsterSprite.PaletteCount; i++)
        {
            monsterFrontPalettes[i] = MonsterSprite.Create(false, i);
            monsterBackPalettes[i] = MonsterSprite.Create(true, i);
        }
        lootSprites = LootSprite.CreateCatalogSprites();

        player = new GameObject("Traveler").AddComponent<SpriteRenderer>();
        adventure = new AdventureActor(player);

        var args = Environment.GetCommandLineArgs();
        worldTesting = Array.IndexOf(args, "--world-test") >= 0;
        mpTesting = Array.IndexOf(args, "--mp-test") >= 0;
        mpRole = ArgValue(args, "--mp-role");
        authTesting = Array.IndexOf(args, "--auth-test") >= 0;
        monsterTesting = Array.IndexOf(args, "--monster-test") >= 0;
        expTesting = Array.IndexOf(args, "--exp-test") >= 0;
        combatTesting = expTesting || Array.IndexOf(args, "--combat-test") >= 0;
        lootTesting = Array.IndexOf(args, "--loot-test") >= 0;
        invTesting = Array.IndexOf(args, "--inv-test") >= 0;
        authTestUser = ArgValue(args, "--auth-user");
        authTestPass = ArgValue(args, "--auth-pass");
        authTestChar = ArgValue(args, "--auth-char");
        authTestMode = ArgValue(args, "--auth-mode");

        SetVisible(false);
    }

    private void OnDestroy()
    {
        ClearRemotes();
        ClearMonsters();
        ClearLoot();
        lootCursor.Dispose();
        redweir?.Dispose();
        if (thaiOsFont != null)
        {
            Destroy(thaiOsFont);
            thaiOsFont = null;
        }
    }

    private Font EnsureThaiFont()
    {
        if (thaiOsFont == null && !Application.isBatchMode)
            thaiOsFont = Font.CreateDynamicFontFromOSFont(new[] { "Tahoma", "Leelawadee UI", "Segoe UI", "Arial Unicode MS" }, 14);
        return thaiOsFont;
    }

    private bool IsPointerBlockedByUi(Vector2 screen)
    {
        bool inHud = screen.x <= 360 && screen.y >= Screen.height - 114;
        bool inStats = localStats != null && screen.x <= 274 && screen.y >= Screen.height - 324;
        bool inInv = inventoryUi.IsPointerOver(screen);
        return inHud || inStats || inInv || (CityMode && !inventoryUi.IsOpen && redweir.BlocksPointer(screen));
    }

    private void SetVisible(bool value)
    {
        player.enabled = value;
        floor.gameObject.SetActive(value && !CityMode);
        pad.gameObject.SetActive(value && !CityMode);
        shadow.gameObject.SetActive(value);
        localRing.gameObject.SetActive(value);
        redweir?.SetVisible(value && CityMode);
        marker.gameObject.SetActive(false);
        targetRing.gameObject.SetActive(false);
    }

    private void ClearRemotes()
    {
        foreach (var remote in remotes.Values)
            remote.Dispose();
        remotes.Clear();
        inSnapshot = false;
        stagedSnapshot.Clear();
    }

    private void ClearMonsters()
    {
        foreach (var monster in monsters.Values)
            monster.Dispose();
        monsters.Clear();
        stagedMonsters.Clear();
        localTargetMonsterId = 0;
        localTargetMonsterGen = 0;
        if (targetRing != null) targetRing.gameObject.SetActive(false);
    }

    private void ClearLoot()
    {
        foreach (var loot in worldLoot.Values)
            loot.Dispose();
        worldLoot.Clear();
        stagedLoot.Clear();
        pendingPickupLootId = string.Empty;
        pendingPickupReqId = string.Empty;
    }

    private void ExitWorldVisuals()
    {
        ClearRemotes();
        ClearMonsters();
        ClearLoot();
        dismissedLootSeq.Clear();
        inventorySlots.Clear();
        stagedInventorySlots.Clear();
        inInventorySnapshot = false;
        inventoryRevision = 0;
        inventoryUi.IsOpen = false;
        pickupFeedback = string.Empty;
        pickupFeedbackUntil = 0f;
        floatingTexts.Clear();
        seenCombatEvents.Clear();
        map = null;
        generation = -1;
        localEntityId = 0;
        localTag = string.Empty;
        localStats = null;
        experience = null;
        expFeedbackUntil = levelGlowUntil = 0;
        localDead = false;
        localHitFlash = 0f;
        localAttackPulse = 0f;
        adventure?.ClearCombat();
        combatStatusBanner = string.Empty;
        SetVisible(false);
    }

    private void SwitchMap(Map next, int seq, Vector3 arrival)
    {
        adventure?.ClearCombat();
        ClearRemotes();
        ClearMonsters();
        ClearLoot();
        if (next.Network != null && (redweir == null || !redweir.IsSurface(next.Network)))
        {
            Debug.LogError("REDWEIR_WORLD_BLOCKED Unmatched client surface");
            ExitWorldVisuals();
            link.LeaveWorld();
            return;
        }
        map = next;
        generation = seq;
        cityLegs.Clear();
        localServerPos = arrival;
        localServerTarget = arrival;
        localMoving = false;
        localLastUpdateTime = Time.unscaledTime;

        SetVisible(true);
        if (!CityMode)
        {
            floor.localScale = new Vector3(map.Limits.X * 2, .18f, map.Limits.Y * 2);
            floor.position = Vector3.down * .09f;
            turf.color = map.Id == "Map_A" ? new Color(.28f, .59f, .47f) : new Color(.36f, .48f, .76f);
            rim.color = turf.color * .55f;
            pad.position = new Vector3(map.Gate.X, .02f, map.Gate.Y);
            cityPoseValid = true;
            player.transform.position = arrival;
            shadow.position = arrival;
            localRing.position = arrival;
        }
        else
        {
            if (!RedweirGameplayPresentation.TryProject(map.Network, arrival, out var planted))
            {
                Debug.LogError("REDWEIR_WORLD_BLOCKED Spawn has no rendered surface");
                ExitWorldVisuals();
                link.LeaveWorld();
                return;
            }
            SetCityAvatarVisible(true);
            player.transform.position = planted;
            shadow.position = planted;
            localRing.position = planted;
            redweir.MoveCamera(planted, 0);
        }
        Physics.SyncTransforms();

        Debug.Log("World " + WorldProtocol.FormatPos(map.Id, generation, arrival.x, arrival.z));
    }

    private void DrainNetworkEvents()
    {
        while (link.TryDequeueEvent(out var evt))
        {
            switch (evt.Kind)
            {
                case NetworkEventKind.Connected:
                    uiFeedback = string.Empty;
                    if (!link.LegacyAutoSync)
                    {
                        screenState = ClientScreenState.Login;
                        authAccount = null;
                        characters.Clear();
                        selectedCharacterId = string.Empty;
                    }
                    break;

                case NetworkEventKind.Disconnected:
                    ExitWorldVisuals();
                    screenState = ClientScreenState.Disconnected;
                    authAccount = null;
                    characters.Clear();
                    selectedCharacterId = string.Empty;
                    localCharacterId = string.Empty;
                    break;

                case NetworkEventKind.AuthOk:
                    authAccount = evt.Auth;
                    lobbyUi.ClearPasswords();
                    uiFeedback = $"Signed in as {authAccount.Username}";
                    screenState = ClientScreenState.CharacterSelect;
                    characters.Clear();
                    selectedCharacterId = string.Empty;
                    Debug.Log($"AUTH_CLIENT OK account={authAccount.AccountId} user={authAccount.Username}");
                    link.RequestCharList();
                    break;

                case NetworkEventKind.AuthError:
                    uiFeedback = AuthLobbyUI.FriendlyAuthError(evt.Code);
                    Debug.Log($"AUTH_CLIENT ERR {evt.Code}");
                    break;

                case NetworkEventKind.LoggedOut:
                    ExitWorldVisuals();
                    authAccount = null;
                    characters.Clear();
                    selectedCharacterId = string.Empty;
                    localCharacterId = string.Empty;
                    uiFeedback = "Logged out.";
                    screenState = ClientScreenState.Login;
                    Debug.Log("AUTH_CLIENT LOGOUT_OK");
                    break;

                case NetworkEventKind.CharListBegin:
                    stagedCharacters.Clear();
                    maxCharacterSlots = evt.MaxSlots;
                    break;

                case NetworkEventKind.CharListItem:
                    stagedCharacters.Add(evt.Character);
                    break;

                case NetworkEventKind.CharListEnd:
                    characters.Clear();
                    characters.AddRange(stagedCharacters);
                    stagedCharacters.Clear();
                    bool stillExists = false;
                    foreach (var ch in characters)
                        if (ch.CharacterId == selectedCharacterId) { stillExists = true; break; }
                    if (!stillExists)
                        selectedCharacterId = characters.Count > 0 ? characters[0].CharacterId : string.Empty;
                    Debug.Log($"AUTH_CLIENT CHAR_LIST count={characters.Count}");
                    break;

                case NetworkEventKind.CharCreated:
                    characters.Add(evt.Character);
                    selectedCharacterId = evt.Character.CharacterId;
                    lobbyUi.ClearNewCharacterInput();
                    uiFeedback = $"Created character {evt.Character.Name} in {evt.Character.MapId}.";
                    Debug.Log($"AUTH_CLIENT CHAR_CREATED {evt.Character.CharacterId} {evt.Character.Name}");
                    break;

                case NetworkEventKind.CharSelected:
                    selectedCharacterId = evt.Character.CharacterId;
                    uiFeedback = $"Selected {evt.Character.Name} ({evt.Character.MapId}).";
                    break;

                case NetworkEventKind.CharError:
                    uiFeedback = AuthLobbyUI.FriendlyCharError(evt.Code);
                    Debug.Log($"AUTH_CLIENT CHAR_ERR {evt.Code}");
                    break;

                case NetworkEventKind.WorldEntered:
                    localEntityId = evt.WorldEntry.EntityId;
                    localCharacterId = evt.WorldEntry.CharacterId;
                    link.SubscribeExperience();
                    localTag = evt.WorldEntry.Name;
                    screenState = ClientScreenState.InWorld;
                    uiFeedback = string.Empty;
                    Debug.Log($"AUTH_CLIENT WORLD_ENTERED entity={localEntityId} char={localCharacterId} name={localTag} map={evt.WorldEntry.MapId} x={evt.WorldEntry.X:F4} z={evt.WorldEntry.Z:F4}");
                    break;

                case NetworkEventKind.MoveRejected:
                    if (CityMode)
                    {
                        cityLegs.Clear();
                        marker.gameObject.SetActive(false);
                    }
                    break;

                case NetworkEventKind.WorldLeft:
                    ExitWorldVisuals();
                    screenState = ClientScreenState.CharacterSelect;
                    uiFeedback = "Returned to Character Select (progress saved).";
                    link.RequestCharList();
                    break;

                case NetworkEventKind.Experience:
                    if (evt.Experience.CharacterId != localCharacterId) break;
                    experience = evt.Experience;
                    if (experience.Gain > 0)
                    {
                        expFeedback = $"+{experience.Gain} EXP";
                        if (experience.Levels > 0)
                        {
                            expFeedback += $"   Level up! Lv {experience.Level}";
                            levelGlowUntil = Time.unscaledTime + 4f;
                            levelGlowLevel = experience.Level;
                        }
                        expFeedbackUntil = Time.unscaledTime + 3f;
                    }
                    break;
                case NetworkEventKind.CharacterStats:
                    localStats = evt.Stats;
                    localDead = localStats.CurrentHp <= 0;
                    Debug.Log($"STATS_SYNC char={localStats.CharacterId} class={localStats.ClassId} lv={localStats.Level} hp={localStats.CurrentHp}/{localStats.MaxHp} sp={localStats.CurrentSp}/{localStats.MaxSp} str={localStats.Base.Str} agi={localStats.Base.Agi} vit={localStats.Base.Vit} int={localStats.Base.Int} dex={localStats.Base.Dex} luk={localStats.Base.Luk} atk={localStats.Derived.Attack} def={localStats.Derived.Defense}");
                    break;

                case NetworkEventKind.AuthRequired:
                    uiFeedback = "Authentication required.";
                    screenState = ClientScreenState.Login;
                    break;

                case NetworkEventKind.StorageError:
                    uiFeedback = "Server storage error occurred.";
                    if (screenState == ClientScreenState.InWorld)
                    {
                        expFeedback = "Storage error. Check after relog.";
                        expFeedbackUntil = Time.unscaledTime + 5f;
                    }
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
                    stagedMonsters.Clear();
                    stagedLoot.Clear();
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

                case NetworkEventKind.MonsterSpawn:
                    HandleMonsterSpawn(evt.Monster);
                    break;

                case NetworkEventKind.MonsterUpdate:
                    HandleMonsterUpdate(evt.Monster);
                    break;

                case NetworkEventKind.MonsterDespawn:
                    HandleMonsterDespawn(evt.MonsterDespawn);
                    break;

                case NetworkEventKind.CombatTarget:
                    HandleCombatTarget(evt.CombatTarget);
                    break;

                case NetworkEventKind.CombatDamage:
                    HandleCombatDamage(evt.CombatDamage);
                    break;

                case NetworkEventKind.CombatDeath:
                    HandleCombatDeath(evt.CombatDeath);
                    break;

                case NetworkEventKind.CombatHp:
                    HandleCombatHp(evt.CombatHp);
                    break;

                case NetworkEventKind.PlayerRespawn:
                    HandlePlayerRespawn(evt.PlayerRespawn);
                    break;

                case NetworkEventKind.CombatError:
                    combatStatusBanner = $"Combat: {evt.Code}";
                    combatBannerTimer = 2.0f;
                    Debug.Log($"COMBAT_ERR_CLIENT {evt.Code}");
                    break;

                case NetworkEventKind.LootSpawn:
                    HandleLootSpawn(evt.Loot);
                    break;

                case NetworkEventKind.LootPublic:
                    HandleLootPublic(evt.LootPublic);
                    break;

                case NetworkEventKind.LootDespawn:
                    HandleLootDespawn(evt.LootDespawn);
                    break;

                case NetworkEventKind.InventoryBegin:
                    HandleInventoryBegin(evt.InventorySnapshot);
                    break;

                case NetworkEventKind.InventoryItem:
                    if (inInventorySnapshot && evt.InventorySlot != null)
                        stagedInventorySlots[evt.InventorySlot.SlotIndex] = evt.InventorySlot;
                    break;

                case NetworkEventKind.InventoryEnd:
                    HandleInventoryEnd(evt.Code, evt.InventoryRevision);
                    break;

                case NetworkEventKind.InventoryDelta:
                    HandleInventoryDelta(evt.InventoryDelta);
                    break;

                case NetworkEventKind.PickupOk:
                    HandlePickupOk(evt.PickupOk);
                    break;

                case NetworkEventKind.PickupErr:
                    HandlePickupErr(evt.PickupErr);
                    break;

                case NetworkEventKind.LegacyPos:
                    HandleLegacyPos(evt.Code);
                    break;
            }
        }
    }

    private void HandleMapChange(MapChangeNotice notice)
    {
        localEntityId = notice.EntityId;
        screenState = ClientScreenState.InWorld;
        var next = Map.All[notice.MapId];
        var arrival = new Vector3(notice.X, 0f, notice.Z);
        if (next != map || notice.Generation != generation)
            SwitchMap(next, notice.Generation, arrival);
    }

    private void HandleSelf(EntitySnapshot state)
    {
        localEntityId = state.EntityId;
        if (localTag != state.Tag || localEntityId != lastPaletteEntity)
        {
            lastPaletteEntity = localEntityId;
            Traveler.MarkIdentity(shadow, Traveler.PaletteForIdentity(state.Tag, localEntityId));
        }
        localTag = state.Tag;
        screenState = ClientScreenState.InWorld;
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

        if (CityMode && !localMoving && cityLegs.Count > 0 &&
            (point - cityWaypoint).sqrMagnitude < .000001f)
            SendCityLeg();

        var markerFlat = marker.position;
        if (CityMode) markerFlat.y = 0f;
        if (!localMoving && Vector3.Distance(point, markerFlat) < .15f)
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
        screenState = ClientScreenState.InWorld;
        if (next != map || seq != generation)
            SwitchMap(next, seq, point);
        else if (point != localServerPos)
            facing = (point - localServerPos).normalized;
        localServerPos = localServerTarget = point;
        localMoving = false;
        localLastUpdateTime = Time.unscaledTime;
        player.transform.position = point;
        shadow.position = point;
        localRing.position = point;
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
            stagedMonsters.Clear();
            stagedLoot.Clear();
            return;
        }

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

        var staleMonsters = new List<int>();
        foreach (int existingMonsterId in monsters.Keys)
        {
            if (!stagedMonsters.ContainsKey(existingMonsterId))
                staleMonsters.Add(existingMonsterId);
        }
        foreach (int mid in staleMonsters)
        {
            monsters[mid].Dispose();
            monsters.Remove(mid);
        }

        foreach (var mEntry in stagedMonsters.Values)
            UpsertMonster(mEntry, logEvent: true);

        var staleLoot = new List<string>();
        foreach (string existingLootId in worldLoot.Keys)
        {
            if (!stagedLoot.ContainsKey(existingLootId))
                staleLoot.Add(existingLootId);
        }
        foreach (string lid in staleLoot)
        {
            worldLoot[lid].Dispose();
            worldLoot.Remove(lid);
        }
        foreach (var lEntry in stagedLoot.Values)
            UpsertLoot(lEntry, showPopup: false, logEvent: true);

        stagedSnapshot.Clear();
        stagedMonsters.Clear();
        stagedLoot.Clear();
        Debug.Log($"MP SNAPSHOT {map.Id} {generation} remotes={remotes.Count} monsters={monsters.Count} loot={worldLoot.Count}");
    }

    private void UpsertRemote(EntitySnapshot state, bool logEvent)
    {
        if (remotes.TryGetValue(state.EntityId, out var existing))
        {
            existing.ApplyState(state);
            return;
        }
        int palette = Traveler.PaletteForIdentity(state.Tag, state.EntityId);
        var created = new RemotePlayerView(state, shadowMat, CityMode ? map.Network : null);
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

    private void HandleMonsterSpawn(MonsterSnapshot state)
    {
        if (inSnapshot)
        {
            if (state.MapId == snapshotMapId)
                stagedMonsters[state.EntityId] = state;
            return;
        }

        if (map == null || state.MapId != map.Id) return;
        UpsertMonster(state, logEvent: true);
    }

    private void UpsertMonster(MonsterSnapshot state, bool logEvent)
    {
        if (monsters.TryGetValue(state.EntityId, out var existing))
        {
            if (existing.SpawnGeneration != state.SpawnGeneration)
            {
                existing.Dispose();
                monsters.Remove(state.EntityId);
            }
            else
            {
                existing.ApplyState(state);
                return;
            }
        }

        int palette = MonsterSprite.PaletteForMonster(state.DefinitionId, state.EntityId);
        var created = new MonsterView(state, monsterFrontPalettes[palette], shadowMat);
        monsters[state.EntityId] = created;
        if (logEvent)
            Debug.Log($"MONSTER_SPAWN id={state.EntityId} def={state.DefinitionId} map={state.MapId} palette={palette} state={MonsterProtocol.FormatAiState(state.AiState)} gen={state.SpawnGeneration} monsters={monsters.Count}");
    }

    private void HandleMonsterUpdate(MonsterSnapshot state)
    {
        if (map == null || state.MapId != map.Id) return;
        if (monsters.TryGetValue(state.EntityId, out var viewItem))
        {
            viewItem.ApplyState(state);
            return;
        }
        link.RequestSnapshot();
    }

    private void HandleMonsterDespawn(MonsterDespawnNotice notice)
    {
        if (inSnapshot)
            stagedMonsters.Remove(notice.EntityId);

        if (monsters.TryGetValue(notice.EntityId, out var viewItem) && viewItem.SpawnGeneration <= notice.SpawnGeneration)
        {
            viewItem.Dispose();
            monsters.Remove(notice.EntityId);
            if (localTargetMonsterId == notice.EntityId)
            {
                localTargetMonsterId = 0;
                localTargetMonsterGen = 0;
                targetRing.gameObject.SetActive(false);
            }
            Debug.Log($"MONSTER_DESPAWN id={notice.EntityId} map={notice.MapId} reason={notice.Reason} gen={notice.SpawnGeneration} monsters={monsters.Count}");
        }
    }

    private void HandleLootSpawn(WorldLootSnapshot snapshot)
    {
        if (dismissedLootSeq.TryGetValue(snapshot.LootId, out long dismissedSeq) && snapshot.EventSeq <= dismissedSeq)
            return;

        if (inSnapshot)
        {
            if (snapshot.MapId == snapshotMapId)
                stagedLoot[snapshot.LootId] = snapshot;
            return;
        }

        if (map == null || snapshot.MapId != map.Id) return;
        UpsertLoot(snapshot, showPopup: true, logEvent: true);
    }

    private void UpsertLoot(WorldLootSnapshot snapshot, bool showPopup, bool logEvent)
    {
        if (dismissedLootSeq.TryGetValue(snapshot.LootId, out long dismissedSeq) && snapshot.EventSeq <= dismissedSeq)
            return;

        if (worldLoot.TryGetValue(snapshot.LootId, out var existing))
        {
            existing.ApplySnapshotTiming(snapshot);
            return;
        }

        if (lootSprites == null || !lootSprites.TryGetValue(snapshot.ItemDefinitionId, out var sprite))
            sprite = lootSprites != null && lootSprites.ContainsKey(ItemCatalog.TestMaterial001Id)
                ? lootSprites[ItemCatalog.TestMaterial001Id]
                : null;
        if (sprite == null) return;

        var viewItem = new LootView(snapshot, sprite, shadowMat);
        worldLoot[snapshot.LootId] = viewItem;
        observedLootSpawns++;
        if (worldLoot.Count > maxObservedLootCount)
            maxObservedLootCount = worldLoot.Count;

        if (logEvent)
            Debug.Log($"LOOT_SPAWN id={snapshot.LootId} item={snapshot.ItemDefinitionId} qty={snapshot.Quantity} owner={snapshot.OwnerName} pub={(snapshot.IsPublic ? 1 : 0)} protMs={snapshot.ProtectRemainingMs} remMs={snapshot.RemainingMs} map={snapshot.MapId} loot={worldLoot.Count}");
    }

    private void HandleLootPublic(WorldLootPublicNotice notice)
    {
        if (map == null || notice.MapId != map.Id) return;
        if (dismissedLootSeq.TryGetValue(notice.LootId, out long dismissedSeq) && notice.EventSeq <= dismissedSeq)
            return;
        if (worldLoot.TryGetValue(notice.LootId, out var viewItem))
        {
            viewItem.MarkPublic(notice.RemainingMs, notice.EventSeq);
            observedLootPublics++;
            Debug.Log($"LOOT_PUBLIC id={notice.LootId} item={viewItem.ItemDefinitionId} remMs={notice.RemainingMs} map={notice.MapId}");
        }
    }

    private void HandleLootDespawn(WorldLootDespawnNotice notice)
    {
        if (dismissedLootSeq.TryGetValue(notice.LootId, out long prev) && notice.EventSeq <= prev)
            return;
        dismissedLootSeq[notice.LootId] = notice.EventSeq;

        if (pendingPickupLootId == notice.LootId)
        {
            pendingPickupLootId = string.Empty;
            pendingPickupReqId = string.Empty;
        }

        if (inSnapshot)
            stagedLoot.Remove(notice.LootId);

        if (worldLoot.TryGetValue(notice.LootId, out var viewItem))
        {
            if (notice.EventSeq < viewItem.LastEventSeq)
                return;
            viewItem.Dispose();
            worldLoot.Remove(notice.LootId);
            observedLootDespawns++;
            Debug.Log($"LOOT_DESPAWN id={notice.LootId} map={notice.MapId} reason={notice.Reason} loot={worldLoot.Count}");
        }
    }

    private void HandleInventoryBegin(InventorySnapshotNotice notice)
    {
        if (notice == null || (!string.IsNullOrEmpty(localCharacterId) && notice.CharacterId != localCharacterId))
            return;
        if (notice.Revision < inventoryRevision)
        {
            inInventorySnapshot = false;
            stagedInventorySlots.Clear();
            return;
        }
        inInventorySnapshot = true;
        inventorySnapshotCharId = notice.CharacterId;
        inventoryCapacity = notice.Capacity;
        inventoryRevision = notice.Revision;
        stagedInventorySlots.Clear();
    }

    private void HandleInventoryEnd(string charId, long revision)
    {
        if (!inInventorySnapshot || charId != inventorySnapshotCharId) return;
        inInventorySnapshot = false;
        if (!string.IsNullOrEmpty(localCharacterId) && charId != localCharacterId)
        {
            stagedInventorySlots.Clear();
            return;
        }
        inventoryRevision = revision;
        inventorySlots.Clear();
        foreach (var kv in stagedInventorySlots)
            inventorySlots[kv.Key] = kv.Value;
        stagedInventorySlots.Clear();
        Debug.Log($"INV_SYNC char={charId} cap={inventoryCapacity} rev={inventoryRevision} slots={inventorySlots.Count}");
    }

    private void HandleInventoryDelta(InventoryDeltaNotice delta)
    {
        if (delta == null || (!string.IsNullOrEmpty(localCharacterId) && delta.CharacterId != localCharacterId))
            return;
        if (delta.Revision <= inventoryRevision)
            return;
        if (delta.Revision > inventoryRevision + 1)
        {
            link.RequestInventory();
            return;
        }
        inventoryRevision = delta.Revision;
        if (delta.Quantity <= 0)
            inventorySlots.Remove(delta.SlotIndex);
        else
            inventorySlots[delta.SlotIndex] = new InventorySlotSnapshot(delta.SlotIndex, delta.ItemDefinitionId, delta.Quantity, delta.ItemInstanceId);
    }

    private void HandlePickupOk(PickupOkNotice ok)
    {
        if (ok == null) return;
        observedPickupOkCount++;
        if (ok.Revision > inventoryRevision)
            link.RequestInventory();
        pickupFeedback = $"+{ok.Quantity} {ok.ItemDefinitionId}";
        pickupFeedbackUntil = Time.unscaledTime + 3.0f;
        SpawnFloatingText(player.transform.position, $"+{ok.Quantity} {ok.ItemDefinitionId}", new Color(0.45f, 1f, 0.72f));
        Debug.Log($"PICKUP_OK_CLIENT loot={ok.LootId} req={ok.RequestId} item={ok.ItemDefinitionId} qty={ok.Quantity} rev={ok.Revision}");
    }

    private void HandlePickupErr(PickupErrNotice err)
    {
        if (err == null) return;
        observedPickupErrCount++;
        if (err.Code == InventoryProtocol.ErrOwnerProtected)
        {
            const string ownerDenyText = "ไม่สามารถเก็บไอเท็มได้";
            pickupFeedback = ownerDenyText;
            pickupFeedbackUntil = Time.unscaledTime + 3.0f;
            combatStatusBanner = ownerDenyText;
            combatBannerTimer = 2.6f;
            SpawnFloatingText(player.transform.position, ownerDenyText, new Color(1f, 0.42f, 0.42f));
        }
        else
        {
            pickupFeedback = err.Code switch
            {
                InventoryProtocol.ErrInvFull => "Inventory full! (Need enough space for full stack)",
                InventoryProtocol.ErrOutOfRange => "Too far away to pick up.",
                InventoryProtocol.ErrExpired => "Loot already expired.",
                InventoryProtocol.ErrAlreadyClaimed => "Loot already claimed.",
                InventoryProtocol.ErrDead => "Cannot pick up while dead.",
                _ => $"Pickup failed: {err.Code}"
            };
            pickupFeedbackUntil = Time.unscaledTime + 3.0f;
        }
        Debug.Log($"PICKUP_ERR_CLIENT code={err.Code} loot={err.LootId} req={err.RequestId}");
    }

    private void SpawnFloatingText(Vector3 worldPos, string text, Color color)
    {
        floatingTexts.Add(new FloatingDamageText
        {
            WorldPos = worldPos + Vector3.up * 1.45f,
            Text = text,
            Color = color,
            Age = 0f,
            Lifetime = 0.95f
        });
    }

    private void HandleCombatTarget(CombatTargetNotice notice)
    {
        if (map == null || notice.MapId != map.Id) return;
        if (notice.AttackerEntityId == localEntityId)
        {
            localTargetMonsterId = notice.TargetEntityId;
            localTargetMonsterGen = notice.TargetGeneration;
            if (localTargetMonsterId == 0)
                targetRing.gameObject.SetActive(false);
        }
    }

    private void HandleCombatDamage(CombatDamageNotice notice)
    {
        if (map == null || notice.MapId != map.Id) return;
        if (!seenCombatEvents.Add(notice.EventId))
        {
            observedDuplicateEvents++;
            return;
        }
        observedDamageEvents++;
        if (notice.AttackerEntityId == localEntityId || notice.TargetEntityId == localEntityId)
            adventure.NoteCombat(Time.timeAsDouble);

        // Attacker visual pulse
        if (notice.AttackerEntityId == localEntityId)
            localAttackPulse = 0.14f;
        else if (remotes.TryGetValue(notice.AttackerEntityId, out var remoteAttacker))
            remoteAttacker.TriggerAttackVisual();
        else if (monsters.TryGetValue(notice.AttackerEntityId, out var monsterAttacker))
            monsterAttacker.TriggerAttackVisual();

        // Target HP & hit feedback
        if (notice.TargetEntityId == localEntityId)
        {
            localHitFlash = 0.18f;
            localDead = notice.TargetHp <= 0;
            if (localStats != null)
            {
                localStats = new CharacterStatsSnapshot(
                    localStats.CharacterId, localStats.ClassId, localStats.Level,
                    notice.TargetHp, localStats.CurrentSp, localStats.Base, localStats.Derived);
            }
            SpawnFloatingText(player.transform.position, $"-{notice.Damage}", new Color(1f, 0.3f, 0.3f));
        }
        else if (monsters.TryGetValue(notice.TargetEntityId, out var mon))
        {
            if (mon.SpawnGeneration == notice.TargetGeneration)
            {
                mon.ApplyAuthoritativeDamage(notice.TargetHp, notice.TargetMaxHp, notice.Tick);
                SpawnFloatingText(mon.VisualPosition, $"-{notice.Damage}", new Color(1f, 0.88f, 0.28f));
            }
        }
        else if (remotes.TryGetValue(notice.TargetEntityId, out var rem))
        {
            rem.ApplyHpState(notice.TargetHp, notice.TargetMaxHp, notice.TargetHp <= 0);
            rem.TriggerHitFlash();
            SpawnFloatingText(rem.VisualPosition, $"-{notice.Damage}", new Color(1f, 0.45f, 0.35f));
        }

        Debug.Log($"COMBAT_DMG evt={notice.EventId} atk={notice.AttackerEntityId} tgt={notice.TargetEntityId} dmg={notice.Damage} hp={notice.TargetHp}/{notice.TargetMaxHp}");
    }

    private void HandleCombatDeath(CombatDeathNotice notice)
    {
        if (map == null || notice.MapId != map.Id) return;
        if (!seenCombatEvents.Add(notice.EventId))
        {
            observedDuplicateEvents++;
            return;
        }
        observedDeathEvents++;

        if (notice.EntityId == localEntityId)
        {
            localDead = true;
            localTargetMonsterId = 0;
            localTargetMonsterGen = 0;
            pendingPickupLootId = string.Empty;
            pendingPickupReqId = string.Empty;
            targetRing.gameObject.SetActive(false);
            marker.gameObject.SetActive(false);
            SpawnFloatingText(player.transform.position, "DEAD", new Color(1f, 0.2f, 0.2f));
        }
        else if (monsters.TryGetValue(notice.EntityId, out var mon) && mon.SpawnGeneration == notice.EntityGeneration)
        {
            mon.MarkDead();
            SpawnFloatingText(mon.VisualPosition, "DEFEATED!", new Color(1f, 0.92f, 0.4f));
            if (localTargetMonsterId == notice.EntityId)
            {
                localTargetMonsterId = 0;
                localTargetMonsterGen = 0;
                targetRing.gameObject.SetActive(false);
            }
        }
        else if (remotes.TryGetValue(notice.EntityId, out var rem))
        {
            rem.ApplyHpState(0, Math.Max(1, rem.MaxHp), true);
            SpawnFloatingText(rem.VisualPosition, "DEAD", new Color(1f, 0.3f, 0.3f));
        }

        Debug.Log($"COMBAT_DEATH evt={notice.EventId} outcome={notice.OutcomeId} dead={notice.EntityId} killer={notice.KillerEntityId}");
    }

    private void HandleCombatHp(CombatHpNotice notice)
    {
        if (map != null && notice.MapId != map.Id) return;
        if (notice.EntityId == localEntityId)
        {
            localDead = notice.IsDead;
            if (localStats != null)
            {
                localStats = new CharacterStatsSnapshot(
                    localStats.CharacterId, localStats.ClassId, localStats.Level,
                    notice.CurrentHp, localStats.CurrentSp, localStats.Base, localStats.Derived);
            }
        }
        else if (remotes.TryGetValue(notice.EntityId, out var rem))
        {
            rem.ApplyHpState(notice.CurrentHp, notice.MaxHp, notice.IsDead);
        }
    }

    private void HandlePlayerRespawn(PlayerRespawnNotice notice)
    {
        if (notice.EntityId == localEntityId)
        {
            localDead = false;
            localTargetMonsterId = 0;
            localTargetMonsterGen = 0;
            targetRing.gameObject.SetActive(false);
            combatStatusBanner = "Respawned at Map_A (Safe Point)";
            combatBannerTimer = 2.5f;
            Debug.Log($"COMBAT_RESPAWN evt={notice.EventId} map={notice.MapId} hp={notice.CurrentHp}/{notice.MaxHp}");
        }
    }

    private bool TryPickMonster(Vector2 screenPos, out MonsterView picked, out float bestDist)
    {
        picked = null;
        bestDist = float.MaxValue;
        foreach (var m in monsters.Values)
        {
            if (m.TryGetClickDistance(view, screenPos, out float d) && d < bestDist)
            {
                bestDist = d;
                picked = m;
            }
        }
        return picked != null;
    }

    private bool TryPickLoot(Vector2 screenPos, out LootView picked, out float bestDist)
    {
        picked = null;
        bestDist = float.MaxValue;
        foreach (var l in worldLoot.Values)
        {
            if (l.TryGetClickDistance(view, screenPos, out float d) && d < bestDist)
            {
                bestDist = d;
                picked = l;
            }
        }
        return picked != null;
    }

    private void BeginClickPickupLoot(LootView clickedLoot)
    {
        if (clickedLoot == null || map == null || localDead) return;
        lootCursor.NotifyLootClick();
        if (localTargetMonsterId > 0)
        {
            localTargetMonsterId = 0;
            localTargetMonsterGen = 0;
            targetRing.gameObject.SetActive(false);
            link.CancelAttack();
        }
        string reqId = $"u_{localEntityId}_{++nextPickupReqSeq}";
        float dist = Vector3.Distance(localServerPos, clickedLoot.GroundPosition);
        if (dist <= InventoryConstants.PickupRange - 0.1f)
        {
            pendingPickupLootId = string.Empty;
            pendingPickupReqId = string.Empty;
            marker.gameObject.SetActive(false);
            link.PickupLoot(clickedLoot.LootId, reqId);
        }
        else
        {
            pendingPickupLootId = clickedLoot.LootId;
            pendingPickupReqId = reqId;
            marker.position = clickedLoot.GroundPosition;
            marker.gameObject.SetActive(true);
            link.Walk(map.Id, generation, clickedLoot.GroundPosition);
        }
    }

    private void SetCityAvatarVisible(bool show)
    {
        if (cityPoseValid && !show) Debug.LogWarning("REDWEIR_VISUAL_SURFACE_MISS local");
        cityPoseValid = show;
        player.enabled = show;
        shadow.gameObject.SetActive(show);
        localRing.gameObject.SetActive(show);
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
        if (CityMode) current.y = 0f;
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

        if (CityMode)
        {
            if (!RedweirGameplayPresentation.TryProject(map.Network, next, out var planted) &&
                !RedweirGameplayPresentation.TryProject(map.Network, localServerPos, out planted))
            {
                SetCityAvatarVisible(false);
                return;
            }
            SetCityAvatarVisible(true);
            next = planted;
        }
        player.transform.position = next;
        localHitFlash = Mathf.Max(0f, localHitFlash - dt);
        localAttackPulse = Mathf.Max(0f, localAttackPulse - dt);
        player.transform.localScale = localAttackPulse > 0f ? Vector3.one * 1.1f : Vector3.one;
        if (localDead)
            player.color = new Color(0.45f, 0.45f, 0.48f, 0.72f);
        else if (localHitFlash > 0f)
            player.color = Color.Lerp(Color.white, new Color(1f, 0.35f, 0.35f, 1f), localHitFlash / 0.18f);
        else
            player.color = Color.white;

        shadow.position = next;
        localRing.position = next;
        if (Vector3.Distance(next, marker.position) < .15f)
            marker.gameObject.SetActive(false);
    }

    private void Orbit(float angle)
    {
        if (CityMode)
        {
            if (cityPoseValid)
            {
                redweir.MoveCamera(player.transform.position, angle - yaw);
                player.transform.rotation = view.transform.rotation;
                if (localDead) adventure.ClearCombat();
                adventure.Draw(DirectionalSpriteController.Sector(facing, view.transform.forward, view.transform.right),
                    localMoving && !localDead, Time.timeAsDouble);
            }
            return;
        }
        yaw = Mathf.Clamp(angle, -90, 90);
        var rotation = Quaternion.Euler(36, 35 + yaw, 0);
        view.transform.SetPositionAndRotation(player.transform.position - rotation * Vector3.forward * 18, rotation);
        player.transform.rotation = rotation;
        if (localDead) adventure.ClearCombat();
        adventure.Draw(DirectionalSpriteController.Sector(facing, view.transform.forward, view.transform.right),
            localMoving && !localDead, Time.timeAsDouble);
    }

    private void SendCityLeg()
    {
        cityWaypoint = cityLegs.Dequeue();
        cityWaypoint.y = 0;
        link.Walk(map.Id, generation, cityWaypoint);
    }

    private bool SelectGround(Vector2 screen)
    {
        Vector3 target;
        if (CityMode)
        {
            if (!cityPoseValid || !redweir.TryPick(screen, out target)) return false;
        }
        else
        {
            if (!floor.GetComponent<Collider>().Raycast(view.ScreenPointToRay(screen), out var hit, 100) ||
                hit.normal.y < .9f) return false;
            target = hit.point;
        }
        if (CityMode)
        {
            if (!redweir.Route(localServerPos, target, cityLegs)) return false;
            SendCityLeg();
        }
        else link.Walk(map.Id, generation, target);
        marker.position = target;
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

    private int CountPlayerSprites()
    {
        int count = 0;
        foreach (var sr in FindObjectsByType<SpriteRenderer>())
        {
            string n = sr.gameObject.name;
            if (n == "Traveler" || n.StartsWith("RemoteTraveler_", StringComparison.Ordinal)) count++;
        }
        return count;
    }

    private int CountMonsterSprites()
    {
        int count = 0;
        foreach (var sr in FindObjectsByType<SpriteRenderer>())
        {
            if (sr.gameObject.name.StartsWith("Monster_", StringComparison.Ordinal)) count++;
        }
        return count;
    }

    private int CountLootSprites()
    {
        int count = 0;
        foreach (var sr in FindObjectsByType<SpriteRenderer>())
        {
            if (sr.gameObject.name.StartsWith("Loot_", StringComparison.Ordinal)) count++;
        }
        return count;
    }

    private void Update()
    {
        fps = Mathf.Lerp(fps, 1 / Mathf.Max(Time.unscaledDeltaTime, .001f), .1f);
        DrainNetworkEvents();

        if (map == null || screenState != ClientScreenState.InWorld)
        {
            lootCursor.ResetCursor();
            if (mpTesting) ExerciseMultiplayer();
            if (authTesting) ExerciseAuthPersistence();
            if (monsterTesting) ExerciseMonsterTest();
            if (combatTesting) ExerciseCombatTest();
            if (lootTesting) ExerciseLootTest();
            if (invTesting) ExerciseInventoryTest();
            return;
        }

        StepLocalVisual(Time.deltaTime);

        var keyboard = Keyboard.current;
        if (keyboard != null && !link.LegacyAutoSync && keyboard.iKey.wasPressedThisFrame)
            inventoryUi.IsOpen = !inventoryUi.IsOpen;
        float turn = keyboard == null ? 0 : (keyboard.eKey.isPressed ? 1 : 0) - (keyboard.qKey.isPressed ? 1 : 0);
        Orbit(yaw + turn * 100 * Time.deltaTime);

        if (!string.IsNullOrEmpty(pendingPickupLootId))
        {
            if (localDead || !worldLoot.TryGetValue(pendingPickupLootId, out var targetLoot))
            {
                pendingPickupLootId = string.Empty;
                pendingPickupReqId = string.Empty;
            }
            else if (Vector3.Distance(localServerPos, targetLoot.GroundPosition) <= InventoryConstants.PickupRange - 0.12f)
            {
                string lootId = targetLoot.LootId;
                string reqId = pendingPickupReqId;
                pendingPickupLootId = string.Empty;
                pendingPickupReqId = string.Empty;
                marker.gameObject.SetActive(false);
                link.Walk(map.Id, generation, localServerPos);
                link.PickupLoot(lootId, reqId);
            }
        }

        foreach (var remote in remotes.Values)
            remote.TickVisual(Time.deltaTime, view);

        foreach (var monster in monsters.Values)
            monster.TickVisual(Time.deltaTime, view, monsterFrontPalettes[monster.PaletteIndex], monsterBackPalettes[monster.PaletteIndex]);

        foreach (var loot in worldLoot.Values)
            loot.TickVisual(Time.deltaTime, view, localCharacterId);

        if (localTargetMonsterId > 0 && monsters.TryGetValue(localTargetMonsterId, out var trackedTarget) && !trackedTarget.IsDead)
        {
            targetRing.position = new Vector3(trackedTarget.VisualPosition.x, 0.01f, trackedTarget.VisualPosition.z);
            targetRing.gameObject.SetActive(true);
        }
        else
        {
            targetRing.gameObject.SetActive(false);
        }

        for (int i = floatingTexts.Count - 1; i >= 0; i--)
        {
            var ft = floatingTexts[i];
            ft.Age += Time.deltaTime;
            if (ft.Age >= ft.Lifetime) floatingTexts.RemoveAt(i);
            else floatingTexts[i] = ft;
        }
        if (combatBannerTimer > 0f)
        {
            combatBannerTimer = Mathf.Max(0f, combatBannerTimer - Time.deltaTime);
            if (combatBannerTimer <= 0f) combatStatusBanner = string.Empty;
        }

        var mouse = Mouse.current;
        LootView hoveredLootView = null;
        bool hoveringLoot = false;
        LootView clickedLoot = null;
        MonsterView clickedMonster = null;
        bool hitMon = false;
        bool hitLoot = false;
        float monDist = float.MaxValue;
        float lootDist = float.MaxValue;

        if (mouse != null && !localDead)
        {
            Vector2 screen = mouse.position.ReadValue();
            if (!IsPointerBlockedByUi(screen))
            {
                // C2C authors only safe town walking and normal inventory. Field target/loot
                // selection stays on the existing path; no town fixtures or range rules are added.
                if (!CityMode)
                {
                    hitMon = TryPickMonster(screen, out clickedMonster, out monDist);
                    hitLoot = TryPickLoot(screen, out clickedLoot, out lootDist);
                }
                hoveringLoot = hitLoot && (!hitMon || lootDist <= monDist);
                if (hoveringLoot) hoveredLootView = clickedLoot;
            }
        }

        if (localDead)
            lootCursor.ResetCursor();
        else
            lootCursor.Update(
                hoveringLoot,
                hoveringLoot && mouse != null && mouse.leftButton.isPressed,
                !string.IsNullOrEmpty(pendingPickupLootId),
                Time.deltaTime);

        if (mouse != null && mouse.leftButton.wasPressedThisFrame && !localDead)
        {
            Vector2 screen = mouse.position.ReadValue();
            if (!IsPointerBlockedByUi(screen))
            {
                if (hoveredLootView != null)
                {
                    BeginClickPickupLoot(hoveredLootView);
                }
                else if (hitMon)
                {
                    pendingPickupLootId = string.Empty;
                    pendingPickupReqId = string.Empty;
                    localTargetMonsterId = clickedMonster.EntityId;
                    localTargetMonsterGen = clickedMonster.SpawnGeneration;
                    marker.gameObject.SetActive(false);
                    link.Attack(clickedMonster.EntityId, clickedMonster.SpawnGeneration);
                }
                else
                {
                    pendingPickupLootId = string.Empty;
                    pendingPickupReqId = string.Empty;
                    if (localTargetMonsterId > 0)
                    {
                        localTargetMonsterId = 0;
                        localTargetMonsterGen = 0;
                        targetRing.gameObject.SetActive(false);
                    }
                    SelectGround(screen);
                }
            }
        }

        if (worldTesting) Exercise();
        if (mpTesting) ExerciseMultiplayer();
        if (authTesting) ExerciseAuthPersistence();
        if (monsterTesting) ExerciseMonsterTest();
        if (combatTesting) ExerciseCombatTest();
        if (lootTesting) ExerciseLootTest();
        if (invTesting) ExerciseInventoryTest();
    }

    // Phase 004 regression runner (--world-test).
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

    // Phase 005 regression runner (--mp-test --mp-role A|B).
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
            case 0:
                if (map == null || map.Id != "Map_A" || remotes.Count != 1) return;
                mpPeerId = FirstRemote().EntityId;
                Debug.Log($"MP_TEST A_SEES_B_MAP_A self={localEntityId} selfPalette={Traveler.PaletteForIdentity(localTag, localEntityId)} peer={mpPeerId} peerPalette={FirstRemote().PaletteIndex} localSprites={CountLocalSprites()} totalSprites={CountPlayerSprites()}");
                link.Walk("Map_A", generation, new Vector3(-2.5f, 0f, 2.0f));
                mpStage = 1;
                mpStageTime = Time.time;
                break;

            case 1:
                if (remotes.TryGetValue(mpPeerId, out var peerInA) && peerInA.TotalVisualTravel > 1.2f && Time.time - mpStageTime > 1.2f)
                {
                    Debug.Log($"MP_TEST A_OBSERVED_B_MOVE peer={mpPeerId} travel={peerInA.TotalVisualTravel:F2}");
                    link.Walk("Map_A", generation, new Vector3(map.Gate.X, 0f, map.Gate.Y));
                    mpStage = 2;
                }
                break;

            case 2:
                if (map != null && map.Id == "Map_B" && generation == 1)
                {
                    if (remotes.Count == 0)
                    {
                        Debug.Log($"MP_TEST A_IN_MAP_B_ISOLATED remotes=0 totalSprites={CountPlayerSprites()}");
                        mpStage = 3;
                    }
                    else if (remotes.ContainsKey(mpPeerId))
                    {
                        Debug.Log($"MP_TEST A_SEES_B_MAP_B peer={mpPeerId} remotes={remotes.Count} totalSprites={CountPlayerSprites()}");
                        link.Walk("Map_B", generation, new Vector3(map.Gate.X, 0f, map.Gate.Y));
                        mpStage = 4;
                    }
                }
                break;

            case 3:
                if (map != null && map.Id == "Map_B" && remotes.ContainsKey(mpPeerId))
                {
                    Debug.Log($"MP_TEST A_SEES_B_MAP_B peer={mpPeerId} remotes={remotes.Count} totalSprites={CountPlayerSprites()}");
                    link.Walk("Map_B", generation, new Vector3(map.Gate.X, 0f, map.Gate.Y));
                    mpStage = 4;
                }
                break;

            case 4:
                if (map != null && map.Id == "Map_A" && generation == 2 && remotes.ContainsKey(mpPeerId))
                {
                    Debug.Log($"MP_TEST A_REUNITED_MAP_A peer={mpPeerId} remotes={remotes.Count} localSprites={CountLocalSprites()}");
                    mpStage = 5;
                }
                break;

            case 5:
                if (remotes.Count == 0)
                {
                    Debug.Log($"MP_TEST A_OBSERVED_B_DISCONNECT remotes=0 totalSprites={CountPlayerSprites()}");
                    mpStage = 6;
                }
                break;

            case 6:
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
            case 0:
                if (map == null || map.Id != "Map_A" || remotes.Count != 1) return;
                mpPeerId = FirstRemote().EntityId;
                Debug.Log($"MP_TEST B_SEES_A_MAP_A self={localEntityId} selfPalette={Traveler.PaletteForIdentity(localTag, localEntityId)} peer={mpPeerId} peerPalette={FirstRemote().PaletteIndex} localSprites={CountLocalSprites()} totalSprites={CountPlayerSprites()}");
                link.Walk("Map_A", generation, new Vector3(1.5f, 0f, -2.5f));
                mpStage = 1;
                break;

            case 1:
                if (remotes.TryGetValue(mpPeerId, out var peerA) && peerA.TotalVisualTravel > 1.2f)
                {
                    Debug.Log($"MP_TEST B_OBSERVED_A_MOVE peer={mpPeerId} travel={peerA.TotalVisualTravel:F2}");
                    mpStage = 2;
                }
                break;

            case 2:
                if (remotes.Count == 0)
                {
                    Debug.Log($"MP_TEST B_OBSERVED_A_LEFT_MAP_A remotes=0 totalSprites={CountPlayerSprites()}");
                    link.Walk("Map_A", generation, new Vector3(map.Gate.X, 0f, map.Gate.Y));
                    mpStage = 3;
                }
                break;

            case 3:
                if (map != null && map.Id == "Map_B" && generation == 1 && remotes.ContainsKey(mpPeerId))
                {
                    Debug.Log($"MP_TEST B_SEES_A_MAP_B peer={mpPeerId} remotes={remotes.Count} totalSprites={CountPlayerSprites()}");
                    mpStageTime = Time.time;
                    mpStage = 4;
                }
                break;

            case 4:
                if (Time.time - mpStageTime > 0.4f)
                {
                    link.Walk("Map_B", generation, new Vector3(map.Gate.X, 0f, map.Gate.Y));
                    mpStage = 5;
                }
                break;

            case 5:
                if (map != null && map.Id == "Map_A" && generation == 2 && remotes.ContainsKey(mpPeerId))
                {
                    Debug.Log($"MP_TEST B_REUNITED_MAP_A peer={mpPeerId} remotes={remotes.Count} localSprites={CountLocalSprites()}");
                    mpStageTime = Time.time;
                    mpStage = 6;
                }
                break;

            case 6:
                if (Time.time - mpStageTime > 0.5f)
                {
                    mpPeerId = localEntityId;
                    link.Toggle();
                    mpStage = 7;
                }
                break;

            case 7:
                if (map == null && link.Status.StartsWith("Disconnected ", StringComparison.Ordinal))
                {
                    Debug.Log("MP_TEST B_DISCONNECTED_CLEAN");
                    mpStageTime = Time.time;
                    mpStage = 8;
                }
                break;

            case 8:
                if (Time.time - mpStageTime > 0.4f)
                {
                    link.Toggle();
                    mpStage = 9;
                }
                break;

            case 9:
                if (map != null && map.Id == "Map_A" && generation == 0 && localEntityId > mpPeerId && remotes.Count == 1)
                {
                    Debug.Log($"MP PASS role=B oldEntity={mpPeerId} newEntity={localEntityId} localSprites={CountLocalSprites()} remotes={remotes.Count}");
                    mpStage = 10;
                    mpStageTime = Time.time;
                }
                break;

            case 10:
                if (Time.time - mpStageTime > 0.8f)
                {
                    mpStage = 11;
                    Application.Quit();
                }
                break;
        }
    }

    // Phase 006 live Unity client test runner (--auth-test).
    private int authStage;
    private float authStageTime;
    private void ExerciseAuthPersistence()
    {
        if (authTestMode == "create_cross_logout")
        {
            switch (authStage)
            {
                case 0:
                    if (screenState != ClientScreenState.Login) return;
                    link.Register(authTestUser, authTestPass);
                    authStage = 1;
                    break;
                case 1:
                    if (screenState != ClientScreenState.CharacterSelect) return;
                    link.CreateCharacter(authTestChar);
                    authStage = 2;
                    break;
                case 2:
                    if (screenState != ClientScreenState.CharacterSelect || string.IsNullOrEmpty(selectedCharacterId)) return;
                    link.EnterWorld(selectedCharacterId);
                    authStage = 3;
                    break;
                case 3:
                    if (screenState != ClientScreenState.InWorld || map == null || map.Id != "Map_A") return;
                    link.Walk("Map_A", generation, new Vector3(map.Gate.X, 0f, map.Gate.Y));
                    authStage = 4;
                    break;
                case 4:
                    if (map == null || map.Id != "Map_B") return;
                    link.Walk("Map_B", generation, new Vector3(1.5f, 0f, 2.0f));
                    authStage = 5;
                    authStageTime = Time.time;
                    break;
                case 5:
                    if (!localMoving && Vector3.Distance(localServerPos, new Vector3(1.5f, 0f, 2.0f)) < 0.1f && Time.time - authStageTime > 0.3f)
                    {
                        Debug.Log($"AUTH_TEST SAVED map={map.Id} x={localServerPos.x:F4} z={localServerPos.z:F4} char={localCharacterId}");
                        link.Logout();
                        authStage = 6;
                    }
                    break;
                case 6:
                    if (screenState == ClientScreenState.Login)
                    {
                        Debug.Log($"AUTH_PASS mode=create_cross_logout user={authTestUser} char={authTestChar}");
                        authStage = 7;
                        Application.Quit();
                    }
                    break;
            }
        }
        else if (authTestMode == "relogin_verify")
        {
            switch (authStage)
            {
                case 0:
                    if (screenState != ClientScreenState.Login) return;
                    link.Login(authTestUser, authTestPass);
                    authStage = 1;
                    break;
                case 1:
                    if (screenState != ClientScreenState.CharacterSelect || characters.Count == 0) return;
                    link.EnterWorld(characters[0].CharacterId);
                    authStage = 2;
                    break;
                case 2:
                    if (screenState != ClientScreenState.InWorld || map == null || localStats == null) return;
                    int palette = Traveler.PaletteForIdentity(localTag, localEntityId);
                    Debug.Log($"AUTH_PASS mode=relogin_verify user={authTestUser} char={localTag} map={map.Id} x={localServerPos.x:F4} z={localServerPos.z:F4} palette={palette} lv={localStats.Level} hp={localStats.CurrentHp}/{localStats.MaxHp} sp={localStats.CurrentSp}/{localStats.MaxSp} localSprites={CountLocalSprites()}");
                    authStage = 3;
                    Application.Quit();
                    break;
            }
        }
    }

    // Phase 007-B live Unity 2-client monster verification (--monster-test).
    private int monsterStage;
    private float monsterStageTime;
    private string monsterIdentitySummary = string.Empty;
    private void ExerciseMonsterTest()
    {
        switch (monsterStage)
        {
            case 0:
                if (screenState != ClientScreenState.Login) return;
                link.Register(authTestUser, authTestPass);
                monsterStage = 1;
                break;

            case 1:
                if (screenState != ClientScreenState.CharacterSelect) return;
                link.CreateCharacter(authTestChar);
                monsterStage = 2;
                break;

            case 2:
                if (screenState != ClientScreenState.CharacterSelect || string.IsNullOrEmpty(selectedCharacterId)) return;
                link.EnterWorld(selectedCharacterId);
                monsterStage = 3;
                break;

            case 3:
                if (screenState != ClientScreenState.InWorld || map == null || map.Id != "Map_A") return;
                Debug.Log($"MONSTER_TEST MAP_A_ISOLATED user={authTestUser} monsters={monsters.Count} monsterSprites={CountMonsterSprites()}");
                link.Walk("Map_A", generation, new Vector3(map.Gate.X, 0f, map.Gate.Y));
                monsterStage = 4;
                break;

            case 4:
                if (map == null || map.Id != "Map_B" || monsters.Count < 2) return;
                var ids = new List<int>(monsters.Keys);
                ids.Sort();
                var parts = new List<string>();
                foreach (int mid in ids)
                {
                    var m = monsters[mid];
                    parts.Add($"{m.EntityId}:{m.DefinitionId}:{m.PaletteIndex}");
                }
                monsterIdentitySummary = string.Join(",", parts);
                // Verify 180-deg camera orbit remains intact while monsters are rendered.
                Vector3 before = player.transform.position;
                Orbit(-90);
                Vector3 vStart = view.transform.position - before;
                Orbit(90);
                Vector3 vEnd = view.transform.position - before;
                vStart.y = vEnd.y = 0;
                if (Vector3.Angle(vStart, vEnd) < 179.9f)
                    throw new InvalidOperationException("Camera orbit failed with monsters active.");
                Orbit(0);
                Debug.Log($"MONSTER_TEST MAP_B_VISIBLE user={authTestUser} monsters={monsters.Count} monsterSprites={CountMonsterSprites()} ids={monsterIdentitySummary}");
                monsterStageTime = Time.time;
                monsterStage = 5;
                break;

            case 5:
                float maxTravel = 0f;
                foreach (var m in monsters.Values)
                    if (m.TotalVisualTravel > maxTravel) maxTravel = m.TotalVisualTravel;
                if (maxTravel > 0.35f && Time.time - monsterStageTime > 1.0f)
                {
                    Debug.Log($"MONSTER_TEST MAP_B_MOVED user={authTestUser} maxTravel={maxTravel:F2} monsterSprites={CountMonsterSprites()}");
                    link.Walk("Map_B", generation, new Vector3(map.Gate.X, 0f, map.Gate.Y));
                    monsterStage = 6;
                }
                break;

            case 6:
                if (map != null && map.Id == "Map_A" && generation == 2)
                {
                    Debug.Log($"MONSTER_TEST PASS user={authTestUser} ids={monsterIdentitySummary} backInMapAMonsters={monsters.Count} monsterSprites={CountMonsterSprites()} localSprites={CountLocalSprites()}");
                    monsterStage = 7;
                    Application.Quit();
                }
                break;
        }
    }

    // Phase 007-C live 2-client Unity combat verification (--combat-test).
    private int combatStage;
    private int combatTargetId;
    private int combatTargetGen;
    private void ExerciseCombatTest()
    {
        switch (combatStage)
        {
            case 0:
                if (screenState != ClientScreenState.Login) return;
                link.Register(authTestUser, authTestPass);
                combatStage = 1;
                break;

            case 1:
                if (screenState != ClientScreenState.CharacterSelect) return;
                link.CreateCharacter(authTestChar);
                combatStage = 2;
                break;

            case 2:
                if (screenState != ClientScreenState.CharacterSelect || string.IsNullOrEmpty(selectedCharacterId)) return;
                link.EnterWorld(selectedCharacterId);
                combatStage = 3;
                break;

            case 3:
                if (screenState != ClientScreenState.InWorld || map == null || map.Id != "Map_A") return;
                link.Walk("Map_A", generation, new Vector3(map.Gate.X, 0f, map.Gate.Y));
                combatStage = 4;
                break;

            case 4:
                if (map == null || map.Id != "Map_B" || monsters.Count < 1) return;
                var ids = new List<int>(monsters.Keys);
                ids.Sort();
                var targetMon = monsters[ids[0]];
                combatTargetId = targetMon.EntityId;
                combatTargetGen = targetMon.SpawnGeneration;
                // Verify 180-deg camera orbit remains intact right before engaging combat.
                Vector3 before = player.transform.position;
                Orbit(-90);
                Vector3 vStart = view.transform.position - before;
                Orbit(90);
                Vector3 vEnd = view.transform.position - before;
                vStart.y = vEnd.y = 0;
                if (Vector3.Angle(vStart, vEnd) < 179.9f)
                    throw new InvalidOperationException("Camera orbit failed in combat test.");
                Orbit(0);
                link.Attack(combatTargetId, combatTargetGen);
                Debug.Log($"COMBAT_TEST ENGAGED user={authTestUser} target={combatTargetId} gen={combatTargetGen}");
                combatStage = 5;
                break;

            case 5:
                if (expTesting)
                {
                    if (expUiObserved && experience != null && experience.Level == 1 &&
                        experience.Exp == observedDeathEvents * 25 && !monsters.ContainsKey(combatTargetId))
                    {
                        Debug.Log($"EXP_UI gain={experience.Gain} exp={experience.Exp}");
                        expUiObserved = false;
                        combatStage = 4;
                    }
                    return;
                }
                if (observedDeathEvents >= 1 && observedDamageEvents >= 2)
                {
                    Debug.Log($"COMBAT_TEST PASS user={authTestUser} target={combatTargetId} dmgEvents={observedDamageEvents} deathEvents={observedDeathEvents} dupEvents={observedDuplicateEvents} localHp={(localStats != null ? localStats.CurrentHp : -1)}");
                    combatStage = 6;
                    Application.Quit();
                }
                break;
        }
    }

    // Phase 007-E live 2-client Unity ground-loot verification (--loot-test --auth-mode owner|observer).
    private int lootStage;
    private float lootStageTime;
    private int lootTargetId;
    private int observerSawProtectedLoot;
    private int observerSawPublicLoot;
    private void ExerciseLootTest()
    {
        switch (lootStage)
        {
            case 0:
                if (screenState != ClientScreenState.Login) return;
                link.Register(authTestUser, authTestPass);
                lootStage = 1;
                break;

            case 1:
                if (screenState != ClientScreenState.CharacterSelect) return;
                link.CreateCharacter(authTestChar);
                lootStage = 2;
                break;

            case 2:
                if (screenState != ClientScreenState.CharacterSelect || string.IsNullOrEmpty(selectedCharacterId)) return;
                link.EnterWorld(selectedCharacterId);
                lootStage = 3;
                break;

            case 3:
                if (screenState != ClientScreenState.InWorld || map == null || map.Id != "Map_A") return;
                link.Walk("Map_A", generation, new Vector3(map.Gate.X, 0f, map.Gate.Y));
                lootStage = 4;
                break;

            case 4:
                if (map == null || map.Id != "Map_B") return;
                if (authTestMode == "observer")
                {
                    // Observer in Map_B MUST see owner's ground loot immediately in protected state!
                    foreach (var lv in worldLoot.Values)
                    {
                        if (!lv.IsPublic) observerSawProtectedLoot++;
                    }
                    if (worldLoot.Count > 0 && observerSawProtectedLoot > 0)
                    {
                        Debug.Log($"LOOT_TEST OBSERVER_SAW_PROTECTED loot={worldLoot.Count} lootSprites={CountLootSprites()}");
                        lootStageTime = Time.time;
                        lootStage = 5;
                    }
                    return;
                }
                // Wait until peer observer is also on Map_B if requested, then engage lowest monster ID.
                if (monsters.Count < 1) return;
                if (remotes.Count < 1 && lootStageTime == 0f)
                {
                    lootStageTime = Time.time;
                    return;
                }
                if (remotes.Count < 1 && Time.time - lootStageTime < 8.0f) return;
                var mids = new List<int>(monsters.Keys);
                mids.Sort();
                var target = monsters[mids[0]];
                lootTargetId = target.EntityId;
                link.Attack(target.EntityId, target.SpawnGeneration);
                Debug.Log($"LOOT_TEST ENGAGED role=owner target={lootTargetId} remotes={remotes.Count}");
                lootStage = 5;
                break;

            case 5:
                if (authTestMode == "observer")
                {
                    // Verify observer ALSO witnesses protection -> PUBLIC transition and then EXPIRED despawn -> 0 sprites!
                    if (observedLootPublics > 0)
                        observerSawPublicLoot = observedLootPublics;
                    if (observerSawPublicLoot > 0 && observedLootDespawns >= observedLootSpawns && worldLoot.Count == 0 && CountLootSprites() == 0)
                    {
                        Debug.Log($"LOOT_TEST PASS role=observer deaths={observedDeathEvents} maxLoot={maxObservedLootCount} publics={observerSawPublicLoot} despawns={observedLootDespawns} currentLoot={worldLoot.Count} lootSprites={CountLootSprites()}");
                        lootStage = 7;
                        Application.Quit();
                    }
                    return;
                }
                // Owner mode: wait for loot drop; if no-drop roll occurred on this kill, attack next available monster.
                if (worldLoot.Count > 0)
                {
                    Vector3 before = player.transform.position;
                    Orbit(-90);
                    Vector3 vStart = view.transform.position - before;
                    Orbit(90);
                    Vector3 vEnd = view.transform.position - before;
                    vStart.y = vEnd.y = 0;
                    if (Vector3.Angle(vStart, vEnd) < 179.9f)
                        throw new InvalidOperationException("Camera orbit failed with ground loot active.");
                    Orbit(0);
                    Debug.Log($"LOOT_TEST VISIBLE role=owner loot={worldLoot.Count} lootSprites={CountLootSprites()} monsterSprites={CountMonsterSprites()}");
                    lootStage = 6;
                    return;
                }
                if (observedDeathEvents >= 1 && !monsters.ContainsKey(lootTargetId) && monsters.Count > 0)
                {
                    var nextIds = new List<int>(monsters.Keys);
                    nextIds.Sort();
                    var nextTarget = monsters[nextIds[0]];
                    lootTargetId = nextTarget.EntityId;
                    link.Attack(nextTarget.EntityId, nextTarget.SpawnGeneration);
                }
                break;

            case 6:
                // Wait for public unlock (LPUBLIC) and expiration despawn (LDESPAWN) -> 0 sprites remaining.
                if (observedLootPublics > 0 && observedLootDespawns >= observedLootSpawns && worldLoot.Count == 0 && CountLootSprites() == 0)
                {
                    Debug.Log($"LOOT_TEST PASS role=owner spawned={observedLootSpawns} publics={observedLootPublics} despawned={observedLootDespawns} remainingLoot={worldLoot.Count} lootSprites={CountLootSprites()}");
                    lootStage = 7;
                    Application.Quit();
                }
                break;
        }
    }

    // Phase 007-F live 2-client Unity inventory & pickup verification (--inv-test --auth-mode owner|observer).
    private int invStage;
    private int invTargetId;
    private float invStageTime;
    private bool invObserverTestedProtect;
    private void ExerciseInventoryTest()
    {
        switch (invStage)
        {
            case 0:
                if (screenState != ClientScreenState.Login) return;
                link.Register(authTestUser, authTestPass);
                invStage = 1;
                break;

            case 1:
                if (screenState != ClientScreenState.CharacterSelect) return;
                link.CreateCharacter(authTestChar);
                invStage = 2;
                break;

            case 2:
                if (screenState != ClientScreenState.CharacterSelect || string.IsNullOrEmpty(selectedCharacterId)) return;
                link.EnterWorld(selectedCharacterId);
                invStage = 3;
                break;

            case 3:
                if (screenState != ClientScreenState.InWorld || map == null || map.Id != "Map_A") return;
                inventoryUi.IsOpen = true;
                link.Walk("Map_A", generation, new Vector3(map.Gate.X, 0f, map.Gate.Y));
                invStage = 4;
                break;

            case 4:
                if (map == null || map.Id != "Map_B") return;
                if (authTestMode == "observer")
                {
                    if (!invObserverTestedProtect && worldLoot.Count > 0)
                    {
                        foreach (var l in worldLoot.Values)
                        {
                            invObserverTestedProtect = true;
                            link.Walk(map.Id, generation, l.GroundPosition);
                            invStageTime = Time.time;
                            invStage = 5;
                            break;
                        }
                    }
                    return;
                }
                if (monsters.Count < 1) return;
                if (remotes.Count < 1 && invStageTime == 0f)
                {
                    invStageTime = Time.time;
                    return;
                }
                if (remotes.Count < 1 && Time.time - invStageTime < 8.0f) return;
                var mids = new List<int>(monsters.Keys);
                mids.Sort();
                var target = monsters[mids[0]];
                invTargetId = target.EntityId;
                link.Attack(target.EntityId, target.SpawnGeneration);
                invStage = 5;
                break;

            case 5:
                if (authTestMode == "observer")
                {
                    foreach (var l in worldLoot.Values)
                    {
                        if (Vector3.Distance(localServerPos, l.GroundPosition) <= InventoryConstants.PickupRange - 0.1f)
                        {
                            link.PickupLoot(l.LootId, "obs_prot_req");
                            invStage = 6;
                            return;
                        }
                    }
                    if (worldLoot.Count == 0 && observedPickupErrCount == 0 && Time.time - invStageTime > 3.0f)
                    {
                        invStage = 7;
                    }
                    return;
                }
                if (worldLoot.Count > 0)
                {
                    foreach (var l in worldLoot.Values)
                    {
                        BeginClickPickupLoot(l);
                        invStage = 6;
                        return;
                    }
                }
                if (observedDeathEvents >= 1 && !monsters.ContainsKey(invTargetId) && monsters.Count > 0)
                {
                    var nextIds = new List<int>(monsters.Keys);
                    nextIds.Sort();
                    var nextTarget = monsters[nextIds[0]];
                    invTargetId = nextTarget.EntityId;
                    link.Attack(nextTarget.EntityId, nextTarget.SpawnGeneration);
                }
                break;

            case 6:
                if (authTestMode == "observer")
                {
                    if (observedPickupErrCount >= 1 && worldLoot.Count == 0 && CountLootSprites() == 0)
                    {
                        Debug.Log($"INV_TEST PASS role=observer errCount={observedPickupErrCount} loot={worldLoot.Count} sprites={CountLootSprites()} invSlots={inventorySlots.Count}");
                        invStage = 8;
                        Application.Quit();
                    }
                    return;
                }
                if (observedPickupOkCount >= 1 && inventorySlots.Count >= 1 && inventoryRevision >= 1)
                {
                    Vector3 before = player.transform.position;
                    Orbit(-90);
                    Vector3 vStart = view.transform.position - before;
                    Orbit(90);
                    Vector3 vEnd = view.transform.position - before;
                    vStart.y = vEnd.y = 0;
                    if (Vector3.Angle(vStart, vEnd) < 179.9f)
                        throw new InvalidOperationException("Camera orbit failed with Inventory UI open.");
                    Orbit(0);
                    Debug.Log($"INV_TEST PASS role=owner pickOk={observedPickupOkCount} rev={inventoryRevision} slots={inventorySlots.Count} cap={inventoryCapacity} remLoot={worldLoot.Count} lootSprites={CountLootSprites()}");
                    invStage = 8;
                    Application.Quit();
                }
                break;

            case 7:
                if (worldLoot.Count == 0 && CountLootSprites() == 0)
                {
                    Debug.Log($"INV_TEST PASS role=observer observedDespawn=1 loot={worldLoot.Count} sprites={CountLootSprites()}");
                    invStage = 8;
                    Application.Quit();
                }
                break;
        }
    }

    private System.Collections.IEnumerator Capture(int step)
    {
        // Wait out the startup fade. A hidden Windows player may have no backbuffer.
        yield return new WaitForSecondsRealtime(.35f);
        yield return new WaitForEndOfFrame();
        var image = ScreenCapture.CaptureScreenshotAsTexture();
        if (!image)
        {
            Debug.Log("WORLD capture unavailable for hidden player");
            yield break;
        }
        var folder = System.IO.Path.GetDirectoryName(Application.dataPath);
        string file = $"map-{System.Diagnostics.Process.GetCurrentProcess().Id}-{step}.png";
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, file), image.EncodeToPNG());
        Destroy(image);
    }

    private void DrawNameplate(Vector3 worldPos, string text)
    {
        var screen = view.WorldToScreenPoint(worldPos + (CityMode ? view.transform.up * 2f : Vector3.up * 1.75f));
        if (screen.z <= 0f) return;
        float width = Mathf.Max(74f, text.Length * 8.2f + 14f);
        GUI.Box(new Rect(screen.x - width * 0.5f, Screen.height - screen.y - 22f - (CityMode ? 4f : 0f), width, 22f), text);
    }

    private void DrawLootLabel(Vector3 worldPos, string text, Color labelColor)
    {
        var screen = view.WorldToScreenPoint(worldPos + Vector3.up * 0.85f);
        if (screen.z <= 0f) return;
        float width = Mathf.Max(110f, text.Length * 7.6f + 16f);
        Color prev = GUI.contentColor;
        GUI.contentColor = labelColor;
        GUI.Box(new Rect(screen.x - width * 0.5f, Screen.height - screen.y - 20f, width, 20f), text);
        GUI.contentColor = prev;
    }

    private void DrawMonsterHpBar(Vector3 worldPos, int currentHp, int maxHp)
    {
        if (barPixel == null || maxHp <= 0) return;
        var screen = view.WorldToScreenPoint(worldPos + Vector3.up * 1.48f);
        if (screen.z <= 0f) return;
        float width = 76f;
        float height = 8f;
        float x = screen.x - width * 0.5f;
        float y = Screen.height - screen.y - 6f;
        float ratio = Mathf.Clamp01((float)currentHp / maxHp);

        Color prev = GUI.color;
        GUI.color = new Color(0.12f, 0.12f, 0.16f, 0.88f);
        GUI.DrawTexture(new Rect(x - 1f, y - 1f, width + 2f, height + 2f), barPixel);
        GUI.color = ratio > 0.5f
            ? new Color(0.28f, 0.86f, 0.42f, 1f)
            : (ratio > 0.25f ? new Color(0.95f, 0.78f, 0.22f, 1f) : new Color(0.92f, 0.26f, 0.24f, 1f));
        GUI.DrawTexture(new Rect(x, y, width * ratio, height), barPixel);
        GUI.color = prev;
    }

    private void DrawFloatingTexts()
    {
        if (floatingTexts.Count == 0) return;
        var prevColor = GUI.contentColor;
        if (thaiFloatStyle == null)
        {
            thaiFloatStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontStyle = FontStyle.Bold,
                fontSize = 15
            };
        }
        var f = EnsureThaiFont();
        if (f != null && thaiFloatStyle.font != f)
            thaiFloatStyle.font = f;

        for (int i = 0; i < floatingTexts.Count; i++)
        {
            var ft = floatingTexts[i];
            float progress = Mathf.Clamp01(ft.Age / ft.Lifetime);
            Vector3 world = ft.WorldPos + Vector3.up * (progress * 1.15f);
            Vector3 screen = view.WorldToScreenPoint(world);
            if (screen.z <= 0f) continue;
            var c = ft.Color;
            c.a = 1f - progress * 0.85f;
            GUI.contentColor = c;
            GUI.Label(new Rect(screen.x - 130f, Screen.height - screen.y - 16f, 260f, 28f), ft.Text, thaiFloatStyle);
        }
        GUI.contentColor = prevColor;
    }

    private void DrawLevelUp()
    {
        float remaining = levelGlowUntil - Time.unscaledTime;
        if (remaining <= 0 || player == null || screenState != ClientScreenState.InWorld) return;
        float age = 4f - remaining;
        var original = GUI.color;
        float alpha = Mathf.Clamp01(remaining * 2f);
        var pos = view.WorldToScreenPoint(player.transform.position);
        if (pos.z > 0 && age < 2f)
        {
            for (int i = 0; i < 24; i++)
            {
                float t = Mathf.Clamp01((age - (i % 4) * 0.09f) / 1.7f);
                float angle = i * Mathf.PI / 12f + t * 2f;
                float radius = 25f + 55f * Mathf.Sin(t * Mathf.PI);
                float x = pos.x + radius * Mathf.Cos(angle);
                float y = Screen.height - pos.y + radius * .35f * Mathf.Sin(angle) - 145f * t;
                GUI.color = new Color(1f, .82f, .25f, Mathf.Sin(t * Mathf.PI));
                GUI.DrawTexture(new Rect(x - 1, y - 7, 2, 14), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(x - 4, y - 1, 8, 2), Texture2D.whiteTexture);
            }
        }
        var rect = new Rect((Screen.width - 300) / 2f, 66, 300, 54);
        GUI.color = new Color(.08f, .055f, .025f, .88f * alpha);
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = new Color(1f, .83f, .34f, alpha);
        var style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter,
            fontSize = 24, fontStyle = FontStyle.Bold };
        style.normal.textColor = Color.white;
        GUI.Label(rect, $"LEVEL UP!   Lv {levelGlowLevel}", style);
        GUI.color = original;
    }

    private void OnGUI()
    {
        if (!link.LegacyAutoSync)
        {
            if (screenState == ClientScreenState.Disconnected)
            {
                lobbyUi.DrawConnecting(link.Status, link.Online, () => link.Toggle());
                return;
            }
            if (screenState == ClientScreenState.Login)
            {
                lobbyUi.DrawLogin(
                    link.Status,
                    uiFeedback,
                    (u, p) => { uiFeedback = "Signing in..."; link.Login(u, p); },
                    (u, p) => { uiFeedback = "Registering..."; link.Register(u, p); },
                    () => link.Toggle());
                return;
            }
            if (screenState == ClientScreenState.CharacterSelect)
            {
                lobbyUi.DrawCharacterSelect(
                    authAccount != null ? authAccount.Username : string.Empty,
                    characters,
                    maxCharacterSlots,
                    selectedCharacterId,
                    uiFeedback,
                    cid => { selectedCharacterId = cid; link.SelectCharacter(cid); },
                    cid => { uiFeedback = "Entering world..."; link.EnterWorld(cid); },
                    name => { uiFeedback = "Creating character..."; link.CreateCharacter(name); },
                    () => link.RequestCharList(),
                    () => link.Logout());
                return;
            }
        }

        // In-World HUD (also used by legacy Phase 004/005 test mode).
        var status = link.Status;
        if (status.StartsWith("Connected ", StringComparison.Ordinal))
            status = string.IsNullOrEmpty(localTag) ? status.Substring(0, 18) : $"Connected {localTag}";

        GUI.Box(new Rect(12, 12, 344, 98), "");
        GUI.Label(new Rect(22, 16, 326, 22), $"{status}    {fps:F0} FPS");
        if (map != null)
        {
            Vector3 pos = player.transform.position;
            GUI.Label(new Rect(22, 40, 210, 22), $"{map.Id}  X {pos.x:F2}  Z {pos.z:F2}");
            GUI.Label(new Rect(22, 60, 214, 20), $"Peers: {remotes.Count}  Mon: {monsters.Count}  Loot: {worldLoot.Count}");

            if (!CityMode && map.Destination != null)
            {
                var gate = view.WorldToScreenPoint(pad.position);
                if (gate.z > 0f)
                    GUI.Box(new Rect(gate.x - 40, Screen.height - gate.y - 48, 80, 24), map.Destination);
            }
            if (CityMode && !inventoryUi.IsOpen)
                redweir.DrawMinimap(player.transform.position, cityPoseValid, remotes.Values);

            if ((!CityMode || cityPoseValid) && !string.IsNullOrEmpty(localTag))
                DrawNameplate(player.transform.position, localDead ? $"You [{localTag}] [DEAD]" : $"You [{localTag}]");

            foreach (var remote in remotes.Values)
                if (!CityMode || remote.IsVisualVisible)
                    DrawNameplate(remote.VisualPosition, remote.IsDead ? $"{remote.Tag} [DEAD]" : remote.Tag);

            foreach (var monster in monsters.Values)
            {
                DrawNameplate(monster.VisualPosition, $"{monster.DisplayName} #{monster.EntityId} [{MonsterProtocol.FormatAiState(monster.AiState)}]");
                DrawMonsterHpBar(monster.VisualPosition, monster.CurrentHp, monster.MaxHp);
            }

            foreach (var loot in worldLoot.Values)
            {
                Color labelColor = loot.ItemDefinitionId == ItemCatalog.TestMaterial002Id
                    ? new Color(1f, 0.88f, 0.35f)
                    : new Color(0.60f, 0.96f, 1f);
                DrawLootLabel(loot.VisualPosition, loot.DisplayName, labelColor);
            }

            DrawFloatingTexts();
        }

        if (!link.LegacyAutoSync && screenState == ClientScreenState.InWorld)
        {
            if (GUI.Button(new Rect(240, 36, 106, 22), "Characters"))
                link.LeaveWorld();
            if (GUI.Button(new Rect(240, 62, 106, 22), "Logout"))
                link.Logout();
        }
        else
        {
            if (GUI.Button(new Rect(248, 37, 98, 24), link.Online ? "Disconnect" : "Reconnect"))
                link.Toggle();
        }
        GUI.Label(new Rect(22, 84, 326, 20), CityMode ?
            "Safe town   I Inventory   O Overview   Right drag" : "Click ground/loot/monster   I Inv   Q/E Orbit");

        if (localStats != null && screenState == ClientScreenState.InWorld)
        {
            if (!link.LegacyAutoSync && GUI.Button(new Rect(12, 292, 134, 26), inventoryUi.IsOpen ? $"Close Inv ({inventorySlots.Count}/{inventoryCapacity})" : $"Inventory ({inventorySlots.Count}/{inventoryCapacity})"))
                inventoryUi.IsOpen = !inventoryUi.IsOpen;
            string cls = CharacterClassCatalog.DisplayNameOf(localStats.ClassId);
            string deadTag = localDead ? " [DEAD]" : string.Empty;
            GUI.Box(new Rect(12, 118, 256, 168), "");
            GUI.Label(new Rect(22, 122, 238, 20), $"{localTag}  [{cls}]  Lv {localStats.Level}{deadTag}");
            GUI.Label(new Rect(22, 142, 238, 20), $"HP {localStats.CurrentHp}/{localStats.MaxHp}   SP {localStats.CurrentSp}/{localStats.MaxSp}");
            GUI.Label(new Rect(22, 162, 238, 20), $"STR {localStats.Base.Str}   AGI {localStats.Base.Agi}   VIT {localStats.Base.Vit}");
            GUI.Label(new Rect(22, 182, 238, 20), $"INT {localStats.Base.Int}   DEX {localStats.Base.Dex}   LUK {localStats.Base.Luk}");
            GUI.Label(new Rect(22, 202, 238, 20), $"ATK {localStats.Derived.Attack}   DEF {localStats.Derived.Defense}  (Debug)");
            if (experience != null && experience.Level == localStats.Level)
            {
                string progress = experience.Required == 0 ? "MAX" : $"{experience.Exp} / {experience.Required}";
                GUI.Label(new Rect(22, 222, 238, 20), "Base EXP  " + progress);
                float fraction = experience.Required == 0 ? 1f : (float)experience.Exp / experience.Required;
                var color = GUI.color;
                GUI.color = new Color(0.1f, 0.15f, 0.22f);
                GUI.DrawTexture(new Rect(22, 245, 234, 7), Texture2D.whiteTexture);
                GUI.color = new Color(0.35f, 0.92f, 0.76f);
                GUI.DrawTexture(new Rect(22, 245, 234 * fraction, 7), Texture2D.whiteTexture);
                GUI.color = color;
                if (Time.unscaledTime < expFeedbackUntil)
                {
                    GUI.Label(new Rect(22, 256, 238, 22), expFeedback);
                    if (expTesting && Event.current.type == EventType.Repaint)
                    {
                        expUiObserved = experience.Exp == observedDeathEvents * 25;
                        if (experience.Levels > 0 && combatStage == 5)
                        {
                            Debug.Log($"EXP_UI PASS {expFeedback} progress={progress} hp={localStats.CurrentHp}/{localStats.MaxHp} sp={localStats.CurrentSp}/{localStats.MaxSp}");
                            combatStage = 6;
                            Application.Quit();
                        }
                    }
                }
            }
        }

        DrawLevelUp();
        if (screenState == ClientScreenState.InWorld && !link.LegacyAutoSync)
        {
            inventoryUi.Draw(
                inventoryCapacity,
                inventoryRevision,
                inventorySlots,
                lootSprites,
                pickupFeedback,
                Time.unscaledTime < pickupFeedbackUntil,
                () => link.RequestInventory(),
                EnsureThaiFont());
        }
        if (!string.IsNullOrEmpty(combatStatusBanner) && screenState == ClientScreenState.InWorld)
        {
            if (thaiBannerStyle == null)
            {
                thaiBannerStyle = new GUIStyle(GUI.skin.box)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontStyle = FontStyle.Bold,
                    fontSize = 15
                };
                thaiBannerStyle.normal.textColor = new Color(1f, 0.90f, 0.72f);
            }
            var f = EnsureThaiFont();
            if (f != null && thaiBannerStyle.font != f)
                thaiBannerStyle.font = f;
            Color prevBg = GUI.backgroundColor;
            GUI.backgroundColor = new Color(0.72f, 0.16f, 0.18f, 0.95f);
            GUI.Box(new Rect(Screen.width * 0.5f - 170f, 14f, 340f, 34f), combatStatusBanner, thaiBannerStyle);
            GUI.backgroundColor = prevBg;
        }

        if (localDead && screenState == ClientScreenState.InWorld)
        {
            float w = 320f;
            float h = 118f;
            float x = (Screen.width - w) * 0.5f;
            float y = (Screen.height - h) * 0.5f;
            GUI.Box(new Rect(x, y, w, h), "YOU DIED");
            GUI.Label(new Rect(x + 16f, y + 32f, w - 32f, 36f), "Return to Map_A (Safe Point) with full HP/SP?\n(No EXP or item penalty in prototype)");
            if (GUI.Button(new Rect(x + 70f, y + 76f, 180f, 28f), "Respawn at Map_A"))
                link.Respawn();
        }
    }
}
