using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Eternal.Shared;
using UnityEngine;
using static Eternal.Shared.Protocol;

public enum NetworkEventKind
{
    Connected,
    Disconnected,
    AuthOk,
    AuthError,
    LoggedOut,
    CharListBegin,
    CharListItem,
    CharListEnd,
    CharCreated,
    CharSelected,
    CharError,
    WorldEntered,
    WorldLeft,
    CharacterStats,
    Experience,
    Self,
    MapChange,
    SnapBegin,
    Spawn,
    SnapEnd,
    Update,
    Despawn,
    MonsterSpawn,
    MonsterUpdate,
    MonsterDespawn,
    CombatTarget,
    CombatDamage,
    CombatDeath,
    CombatHp,
    PlayerRespawn,
    CombatError,
    LootSpawn,
    LootPublic,
    LootDespawn,
    InventoryBegin,
    InventoryItem,
    InventoryEnd,
    InventoryDelta,
    PickupOk,
    PickupErr,
    LegacyPos,
    MoveRejected,
    AuthRequired,
    StorageError
}

public sealed class NetworkEvent
{
    public NetworkEventKind Kind { get; }
    public EntitySnapshot Entity { get; }
    public MapChangeNotice MapChange { get; }
    public SnapshotHeader SnapHeader { get; }
    public DespawnNotice Despawn { get; }
    public AuthIdentity Auth { get; }
    public CharacterSummary Character { get; }
    public WorldEntryNotice WorldEntry { get; }
    public ProgressNotice Experience { get; }
    public CharacterStatsSnapshot Stats { get; }
    public MonsterSnapshot Monster { get; }
    public MonsterDespawnNotice MonsterDespawn { get; }
    public CombatTargetNotice CombatTarget { get; }
    public CombatDamageNotice CombatDamage { get; }
    public CombatDeathNotice CombatDeath { get; }
    public CombatHpNotice CombatHp { get; }
    public PlayerRespawnNotice PlayerRespawn { get; }
    public WorldLootSnapshot Loot { get; }
    public WorldLootPublicNotice LootPublic { get; }
    public WorldLootDespawnNotice LootDespawn { get; }
    public InventorySnapshotNotice InventorySnapshot { get; }
    public InventorySlotSnapshot InventorySlot { get; }
    public InventoryDeltaNotice InventoryDelta { get; }
    public PickupOkNotice PickupOk { get; }
    public PickupErrNotice PickupErr { get; }
    public long InventoryRevision { get; }
    public string Code { get; }
    public int Count { get; }
    public int MaxSlots { get; }

    private NetworkEvent(
        NetworkEventKind kind,
        EntitySnapshot entity = null,
        MapChangeNotice mapChange = null,
        SnapshotHeader snapHeader = null,
        DespawnNotice despawn = null,
        AuthIdentity auth = null,
        CharacterSummary character = null,
        WorldEntryNotice worldEntry = null,
        CharacterStatsSnapshot stats = null,
        ProgressNotice experience = null,
        MonsterSnapshot monster = null,
        MonsterDespawnNotice monsterDespawn = null,
        CombatTargetNotice combatTarget = null,
        CombatDamageNotice combatDamage = null,
        CombatDeathNotice combatDeath = null,
        CombatHpNotice combatHp = null,
        PlayerRespawnNotice playerRespawn = null,
        WorldLootSnapshot loot = null,
        WorldLootPublicNotice lootPublic = null,
        WorldLootDespawnNotice lootDespawn = null,
        InventorySnapshotNotice inventorySnapshot = null,
        InventorySlotSnapshot inventorySlot = null,
        InventoryDeltaNotice inventoryDelta = null,
        PickupOkNotice pickupOk = null,
        PickupErrNotice pickupErr = null,
        long inventoryRevision = 0,
        string code = null,
        int count = 0,
        int maxSlots = 0)
    {
        Kind = kind;
        Entity = entity;
        MapChange = mapChange;
        SnapHeader = snapHeader;
        Despawn = despawn;
        Auth = auth;
        Character = character;
        WorldEntry = worldEntry;
        Stats = stats;
        Experience = experience;
        Monster = monster;
        MonsterDespawn = monsterDespawn;
        CombatTarget = combatTarget;
        CombatDamage = combatDamage;
        CombatDeath = combatDeath;
        CombatHp = combatHp;
        PlayerRespawn = playerRespawn;
        Loot = loot;
        LootPublic = lootPublic;
        LootDespawn = lootDespawn;
        InventorySnapshot = inventorySnapshot;
        InventorySlot = inventorySlot;
        InventoryDelta = inventoryDelta;
        PickupOk = pickupOk;
        PickupErr = pickupErr;
        InventoryRevision = inventoryRevision;
        Code = code;
        Count = count;
        MaxSlots = maxSlots;
    }

    public static NetworkEvent CreateConnected() => new NetworkEvent(NetworkEventKind.Connected);
    public static NetworkEvent CreateDisconnected() => new NetworkEvent(NetworkEventKind.Disconnected);
    public static NetworkEvent CreateAuthOk(AuthIdentity auth) => new NetworkEvent(NetworkEventKind.AuthOk, auth: auth);
    public static NetworkEvent CreateAuthError(string code) => new NetworkEvent(NetworkEventKind.AuthError, code: code);
    public static NetworkEvent CreateLoggedOut() => new NetworkEvent(NetworkEventKind.LoggedOut);
    public static NetworkEvent CreateCharListBegin(int count, int maxSlots) => new NetworkEvent(NetworkEventKind.CharListBegin, count: count, maxSlots: maxSlots);
    public static NetworkEvent CreateCharListItem(CharacterSummary ch) => new NetworkEvent(NetworkEventKind.CharListItem, character: ch);
    public static NetworkEvent CreateCharListEnd(int count) => new NetworkEvent(NetworkEventKind.CharListEnd, count: count);
    public static NetworkEvent CreateCharCreated(CharacterSummary ch) => new NetworkEvent(NetworkEventKind.CharCreated, character: ch);
    public static NetworkEvent CreateCharSelected(CharacterSummary ch) => new NetworkEvent(NetworkEventKind.CharSelected, character: ch);
    public static NetworkEvent CreateCharError(string code) => new NetworkEvent(NetworkEventKind.CharError, code: code);
    public static NetworkEvent CreateWorldEntered(WorldEntryNotice entry) => new NetworkEvent(NetworkEventKind.WorldEntered, worldEntry: entry);
    public static NetworkEvent CreateWorldLeft() => new NetworkEvent(NetworkEventKind.WorldLeft);
    public static NetworkEvent CreateExperience(ProgressNotice notice) => new NetworkEvent(NetworkEventKind.Experience, experience: notice);
    public static NetworkEvent CreateCharacterStats(CharacterStatsSnapshot stats) => new NetworkEvent(NetworkEventKind.CharacterStats, stats: stats);
    public static NetworkEvent CreateSelf(EntitySnapshot entity) => new NetworkEvent(NetworkEventKind.Self, entity: entity);
    public static NetworkEvent CreateMap(MapChangeNotice notice) => new NetworkEvent(NetworkEventKind.MapChange, mapChange: notice);
    public static NetworkEvent CreateSnapBegin(SnapshotHeader header) => new NetworkEvent(NetworkEventKind.SnapBegin, snapHeader: header);
    public static NetworkEvent CreateSpawn(EntitySnapshot entity) => new NetworkEvent(NetworkEventKind.Spawn, entity: entity);
    public static NetworkEvent CreateSnapEnd(SnapshotHeader header) => new NetworkEvent(NetworkEventKind.SnapEnd, snapHeader: header);
    public static NetworkEvent CreateUpdate(EntitySnapshot entity) => new NetworkEvent(NetworkEventKind.Update, entity: entity);
    public static NetworkEvent CreateDespawn(DespawnNotice notice) => new NetworkEvent(NetworkEventKind.Despawn, despawn: notice);
    public static NetworkEvent CreateMonsterSpawn(MonsterSnapshot monster) => new NetworkEvent(NetworkEventKind.MonsterSpawn, monster: monster);
    public static NetworkEvent CreateMonsterUpdate(MonsterSnapshot monster) => new NetworkEvent(NetworkEventKind.MonsterUpdate, monster: monster);
    public static NetworkEvent CreateMonsterDespawn(MonsterDespawnNotice notice) => new NetworkEvent(NetworkEventKind.MonsterDespawn, monsterDespawn: notice);
    public static NetworkEvent CreateCombatTarget(CombatTargetNotice notice) => new NetworkEvent(NetworkEventKind.CombatTarget, combatTarget: notice);
    public static NetworkEvent CreateCombatDamage(CombatDamageNotice notice) => new NetworkEvent(NetworkEventKind.CombatDamage, combatDamage: notice);
    public static NetworkEvent CreateCombatDeath(CombatDeathNotice notice) => new NetworkEvent(NetworkEventKind.CombatDeath, combatDeath: notice);
    public static NetworkEvent CreateCombatHp(CombatHpNotice notice) => new NetworkEvent(NetworkEventKind.CombatHp, combatHp: notice);
    public static NetworkEvent CreatePlayerRespawn(PlayerRespawnNotice notice) => new NetworkEvent(NetworkEventKind.PlayerRespawn, playerRespawn: notice);
    public static NetworkEvent CreateCombatError(string code) => new NetworkEvent(NetworkEventKind.CombatError, code: code);
    public static NetworkEvent CreateLootSpawn(WorldLootSnapshot loot) => new NetworkEvent(NetworkEventKind.LootSpawn, loot: loot);
    public static NetworkEvent CreateLootPublic(WorldLootPublicNotice notice) => new NetworkEvent(NetworkEventKind.LootPublic, lootPublic: notice);
    public static NetworkEvent CreateLootDespawn(WorldLootDespawnNotice notice) => new NetworkEvent(NetworkEventKind.LootDespawn, lootDespawn: notice);
    public static NetworkEvent CreateInventoryBegin(InventorySnapshotNotice notice) => new NetworkEvent(NetworkEventKind.InventoryBegin, inventorySnapshot: notice);
    public static NetworkEvent CreateInventoryItem(InventorySlotSnapshot slot) => new NetworkEvent(NetworkEventKind.InventoryItem, inventorySlot: slot);
    public static NetworkEvent CreateInventoryEnd(string charId, long revision) => new NetworkEvent(NetworkEventKind.InventoryEnd, code: charId, inventoryRevision: revision);
    public static NetworkEvent CreateInventoryDelta(InventoryDeltaNotice delta) => new NetworkEvent(NetworkEventKind.InventoryDelta, inventoryDelta: delta);
    public static NetworkEvent CreatePickupOk(PickupOkNotice ok) => new NetworkEvent(NetworkEventKind.PickupOk, pickupOk: ok);
    public static NetworkEvent CreatePickupErr(PickupErrNotice err) => new NetworkEvent(NetworkEventKind.PickupErr, pickupErr: err);
    public static NetworkEvent CreateLegacyPos(string line) => new NetworkEvent(NetworkEventKind.LegacyPos, code: line);
    public static NetworkEvent CreateMoveRejected() => new NetworkEvent(NetworkEventKind.MoveRejected);
    public static NetworkEvent CreateAuthRequired() => new NetworkEvent(NetworkEventKind.AuthRequired);
    public static NetworkEvent CreateStorageError() => new NetworkEvent(NetworkEventKind.StorageError);
}

public sealed class LocalConnection : MonoBehaviour
{
    private readonly CancellationTokenSource stop = new CancellationTokenSource();
    private readonly ConcurrentQueue<NetworkEvent> inbox = new ConcurrentQueue<NetworkEvent>();
    private readonly ConcurrentQueue<string> outboundCommands = new ConcurrentQueue<string>();
    private readonly AutoResetEvent outboundSignal = new AutoResetEvent(false);
    private volatile string status = "Starting";
    private volatile bool online = true;
    private volatile bool finished;
    private volatile string snapshot;
    private volatile bool legacyAutoSync;
    private string pendingMove;
    private int snapshotRequested;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void StartClient()
    {
        if (RedweirGameplayPresentation.Requested)
        {
            if (!RedweirGameplayPresentation.TryFindPinnedScene(out _, out _, out var detail))
            {
                Debug.LogError("REDWEIR_GAMEPLAY_BLOCKED " + detail);
                Application.Quit(12);
                return;
            }
            var args = Environment.GetCommandLineArgs();
            int portIndex = Array.IndexOf(args, "--port");
            if (portIndex < 0 || portIndex + 1 >= args.Length ||
                !int.TryParse(args[portIndex + 1], out var port) || port == 47777)
            {
                Debug.LogError("REDWEIR_GAMEPLAY_BLOCKED Explicit non-default isolated --port required");
                Application.Quit(12);
                return;
            }
            try { Endpoint(args); }
            catch (ArgumentException)
            {
                Debug.LogError("REDWEIR_GAMEPLAY_BLOCKED Invalid loopback endpoint");
                Application.Quit(12);
                return;
            }
            if (Array.Exists(args, City.IsIncompatibleLaunchArgument))
            {
                Debug.LogError("REDWEIR_GAMEPLAY_BLOCKED City gameplay requires normal login");
                Application.Quit(12);
                return;
            }
            Debug.Log("REDWEIR_CONNECTION_OWNER LocalConnection");
        }
        else if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == RedweirGameplayPresentation.SceneName)
        {
            Debug.LogError("REDWEIR_GAMEPLAY_BLOCKED Explicit Redweir mode required for this city build");
            Application.Quit(12);
            return;
        }
        var host = new GameObject("Local connection");
        DontDestroyOnLoad(host);
        host.AddComponent<LocalConnection>();
    }

    public string Status => status;
    public string Snapshot => snapshot;
    public bool Online => online;
    public bool LegacyAutoSync => legacyAutoSync;

    public bool TryDequeueEvent(out NetworkEvent evt) => inbox.TryDequeue(out evt);

    private void EnqueueCommand(string line)
    {
        outboundCommands.Enqueue(line);
        outboundSignal.Set();
    }

    public void Register(string username, string password) =>
        EnqueueCommand(AccountProtocol.FormatRegister(username, password));

    public void Login(string username, string password) =>
        EnqueueCommand(AccountProtocol.FormatLogin(username, password));

    public void SubscribeExperience() => EnqueueCommand("GET_EXP");
    public void Logout() => EnqueueCommand(AccountProtocol.LogoutVerb);
    public void RequestCharList() => EnqueueCommand(AccountProtocol.CharListVerb);
    public void CreateCharacter(string name) => EnqueueCommand($"{AccountProtocol.CharCreateVerb} {name}");
    public void SelectCharacter(string characterId) => EnqueueCommand($"{AccountProtocol.CharSelectVerb} {characterId}");
    public void EnterWorld(string characterId = null) =>
        EnqueueCommand(string.IsNullOrEmpty(characterId)
            ? AccountProtocol.EnterWorldVerb
            : $"{AccountProtocol.EnterWorldVerb} {characterId}");
    public void LeaveWorld() => EnqueueCommand(AccountProtocol.LeaveWorldVerb);
    public void Attack(int targetEntityId, int targetGeneration) => EnqueueCommand(CombatProtocol.FormatAttack(targetEntityId, targetGeneration));
    public void CancelAttack() => EnqueueCommand(CombatProtocol.CancelAttackVerb);
    public void Respawn() => EnqueueCommand(CombatProtocol.RespawnVerb);
    public void RequestInventory() => EnqueueCommand(InventoryProtocol.GetInventoryVerb);
    public void PickupLoot(string lootId, string requestId) => EnqueueCommand(InventoryProtocol.FormatPickup(lootId, requestId));

    public void Walk(string map, int generation, Vector3 point)
    {
        Interlocked.Exchange(ref pendingMove,
            FormattableString.Invariant($"MOVE {map} {generation} {point.x:F4} {point.z:F4}"));
        outboundSignal.Set();
    }

    public void RequestSnapshot()
    {
        Interlocked.Exchange(ref snapshotRequested, 1);
        outboundSignal.Set();
    }

    public void Toggle()
    {
        online = !online;
        outboundSignal.Set();
    }

    private void Start()
    {
        Application.targetFrameRate = 60;
        bool market = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == MarketGrid.Name;
        if (!market) gameObject.AddComponent<PrototypeWorld>();
        Application.runInBackground = true;
        var args = Environment.GetCommandLineArgs();
        try
        {
            var endpoint = Endpoint(args);
            bool sessionTest = Array.IndexOf(args, "--session-test") >= 0;
            legacyAutoSync = market || Array.IndexOf(args, "--world-test") >= 0 ||
                             Array.IndexOf(args, "--mp-test") >= 0 ||
                             Array.IndexOf(args, "--legacy-test") >= 0;
            Task.Run(() => Run(endpoint, sessionTest));
        }
        catch (ArgumentException e) { Report(e.Message); }
    }

    private void Report(string value)
    {
        status = value;
        Debug.Log("Network " + value);
    }

    private void ClearOutboundQueues()
    {
        Interlocked.Exchange(ref pendingMove, null);
        Interlocked.Exchange(ref snapshotRequested, 0);
        while (outboundCommands.TryDequeue(out _)) { }
    }

    private void Run(IPEndPoint endpoint, bool sessionTest)
    {
        int completed = 0;
        while (!stop.IsCancellationRequested)
        {
            if (!online)
            {
                outboundSignal.WaitOne(100);
                continue;
            }

            if (sessionTest)
            {
                if (RunSessionTestCycle(endpoint, ref completed))
                    return;
                stop.Token.WaitHandle.WaitOne(1000);
                continue;
            }

            RunGameCycle(endpoint);
            stop.Token.WaitHandle.WaitOne(1000);
        }
    }

    // Preserves exact Phase 003 --session-test lifecycle behavior.
    private bool RunSessionTestCycle(IPEndPoint endpoint, ref int completed)
    {
        try
        {
            Report("Connecting " + endpoint);
            using var socket = new TcpClient(endpoint.AddressFamily) { NoDelay = true };
            var connect = socket.ConnectAsync(endpoint.Address, endpoint.Port);
            if (!connect.Wait(HandshakeMs)) throw new TimeoutException();
            using var stream = socket.GetStream();
            Send(stream, Hello);
            string reply = Read(stream, HandshakeMs);
            if (!reply.StartsWith(Welcome, StringComparison.Ordinal) ||
                !Guid.TryParseExact(reply.Substring(Welcome.Length), "N", out var id))
                throw new FormatException();
            Report("Connected " + id.ToString("N"));
            Send(stream, Eternal.Shared.Protocol.Ping);
            if (Read(stream, HandshakeMs) != Pong) throw new FormatException();
            Report("PONG " + id.ToString("N"));
            for (int i = 0; i < 20 && online && !stop.IsCancellationRequested; i++)
                Thread.Sleep(100);
            Send(stream, Bye);
            if (Read(stream, HandshakeMs) != Bye) throw new FormatException();
            Report("Disconnected " + id.ToString("N"));
            if (++completed == 2) { finished = true; return true; }
        }
        catch (Exception e)
        {
            Report("Connection lost " + e.GetType().Name);
        }
        finally
        {
            snapshot = null;
            ClearOutboundQueues();
        }
        return false;
    }

    private void RunGameCycle(IPEndPoint endpoint)
    {
        using var connStop = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        Task writerTask = null;
        try
        {
            ClearOutboundQueues();
            Report("Connecting " + endpoint);
            using var socket = new TcpClient(endpoint.AddressFamily) { NoDelay = true };
            var connect = socket.ConnectAsync(endpoint.Address, endpoint.Port);
            if (!connect.Wait(HandshakeMs)) throw new TimeoutException();
            using var stream = socket.GetStream();
            var writeLock = new object();

            void SafeSend(string line)
            {
                lock (writeLock) Send(stream, line);
            }

            SafeSend(Hello);
            string reply = Read(stream, HandshakeMs);
            if (!reply.StartsWith(Welcome, StringComparison.Ordinal) ||
                !Guid.TryParseExact(reply.Substring(Welcome.Length), "N", out var id))
                throw new FormatException();
            Report("Connected " + id.ToString("N"));
            inbox.Enqueue(NetworkEvent.CreateConnected());

            if (legacyAutoSync)
                SafeSend(Sync);

            writerTask = Task.Run(() =>
            {
                var pingClock = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    while (online && !connStop.IsCancellationRequested)
                    {
                        while (outboundCommands.TryDequeue(out string cmd))
                            SafeSend(cmd);

                        string move = Interlocked.Exchange(ref pendingMove, null);
                        if (move != null) SafeSend(move);

                        if (Interlocked.Exchange(ref snapshotRequested, 0) != 0)
                            SafeSend(Eternal.Shared.Protocol.Snapshot);

                        if (pingClock.ElapsedMilliseconds >= 2000)
                        {
                            pingClock.Restart();
                            SafeSend(Eternal.Shared.Protocol.Ping);
                        }

                        outboundSignal.WaitOne(25);
                    }

                    if (!connStop.IsCancellationRequested)
                        SafeSend(Bye);
                }
                catch (Exception) { }
            });

            while (!connStop.IsCancellationRequested)
            {
                string line = Read(stream, IdleMs);
                if (line == Bye)
                {
                    Report("Disconnected " + id.ToString("N"));
                    break;
                }
                if (line == Pong) continue;
                if (line == InvalidMove) { inbox.Enqueue(NetworkEvent.CreateMoveRejected()); continue; }
                if (line == AuthRequired) { inbox.Enqueue(NetworkEvent.CreateAuthRequired()); continue; }
                if (line == Unauthorized) { continue; }
                if (line == StorageError) { inbox.Enqueue(NetworkEvent.CreateStorageError()); continue; }
                if (line == AccountProtocol.LogoutOk) { inbox.Enqueue(NetworkEvent.CreateLoggedOut()); continue; }
                if (line == AccountProtocol.WorldLeft) { inbox.Enqueue(NetworkEvent.CreateWorldLeft()); continue; }

                if (AccountProtocol.TryParseAuthOk(line, out var auth))
                {
                    inbox.Enqueue(NetworkEvent.CreateAuthOk(auth));
                    continue;
                }
                if (AccountProtocol.TryParseError(line, AccountProtocol.AuthErrPrefix, out var authErr))
                {
                    inbox.Enqueue(NetworkEvent.CreateAuthError(authErr));
                    continue;
                }
                if (AccountProtocol.TryParseCharListBegin(line, out int listCount, out int maxSlots))
                {
                    inbox.Enqueue(NetworkEvent.CreateCharListBegin(listCount, maxSlots));
                    continue;
                }
                if (AccountProtocol.TryParseCharacterSummary(line, AccountProtocol.CharItemPrefix, out var chItem))
                {
                    inbox.Enqueue(NetworkEvent.CreateCharListItem(chItem));
                    continue;
                }
                if (AccountProtocol.TryParseCharListEnd(line, out int endCount))
                {
                    inbox.Enqueue(NetworkEvent.CreateCharListEnd(endCount));
                    continue;
                }
                if (AccountProtocol.TryParseCharacterSummary(line, AccountProtocol.CharCreatedPrefix, out var chCreated))
                {
                    inbox.Enqueue(NetworkEvent.CreateCharCreated(chCreated));
                    continue;
                }
                if (AccountProtocol.TryParseCharacterSummary(line, AccountProtocol.CharSelectedPrefix, out var chSelected))
                {
                    inbox.Enqueue(NetworkEvent.CreateCharSelected(chSelected));
                    continue;
                }
                if (AccountProtocol.TryParseError(line, AccountProtocol.CharErrPrefix, out var charErr))
                {
                    inbox.Enqueue(NetworkEvent.CreateCharError(charErr));
                    continue;
                }
                if (AccountProtocol.TryParseWorldEntered(line, out var worldEntry))
                {
                    inbox.Enqueue(NetworkEvent.CreateWorldEntered(worldEntry));
                    continue;
                }
                if (ProgressNotice.TryParse(line, out var progress))
                {
                    inbox.Enqueue(NetworkEvent.CreateExperience(progress));
                    continue;
                }
                if (StatsProtocol.TryParseStats(line, out var statsSnapshot))
                {
                    inbox.Enqueue(NetworkEvent.CreateCharacterStats(statsSnapshot));
                    continue;
                }
                if (WorldProtocol.TryParseSelf(line, out var self))
                {
                    snapshot = WorldProtocol.FormatPos(self.MapId, self.Generation, self.X, self.Z);
                    inbox.Enqueue(NetworkEvent.CreateSelf(self));
                    continue;
                }
                if (WorldProtocol.TryParseMap(line, out var mapNotice))
                {
                    snapshot = WorldProtocol.FormatPos(mapNotice.MapId, mapNotice.Generation, mapNotice.X, mapNotice.Z);
                    inbox.Enqueue(NetworkEvent.CreateMap(mapNotice));
                    continue;
                }
                if (WorldProtocol.TryParseSnapBegin(line, out var snapBegin))
                {
                    inbox.Enqueue(NetworkEvent.CreateSnapBegin(snapBegin));
                    continue;
                }
                if (WorldProtocol.TryParseSpawn(line, out var spawn))
                {
                    inbox.Enqueue(NetworkEvent.CreateSpawn(spawn));
                    continue;
                }
                if (WorldProtocol.TryParseSnapEnd(line, out var snapEnd))
                {
                    inbox.Enqueue(NetworkEvent.CreateSnapEnd(snapEnd));
                    continue;
                }
                if (WorldProtocol.TryParseUpdate(line, out var update))
                {
                    inbox.Enqueue(NetworkEvent.CreateUpdate(update));
                    continue;
                }
                if (WorldProtocol.TryParseDespawn(line, out var despawn))
                {
                    inbox.Enqueue(NetworkEvent.CreateDespawn(despawn));
                    continue;
                }
                if (MonsterProtocol.TryParseSpawn(line, out var monsterSpawn))
                {
                    inbox.Enqueue(NetworkEvent.CreateMonsterSpawn(monsterSpawn));
                    continue;
                }
                if (MonsterProtocol.TryParseUpdate(line, out var monsterUpdate))
                {
                    inbox.Enqueue(NetworkEvent.CreateMonsterUpdate(monsterUpdate));
                    continue;
                }
                if (MonsterProtocol.TryParseDespawn(line, out var monsterDespawn))
                {
                    inbox.Enqueue(NetworkEvent.CreateMonsterDespawn(monsterDespawn));
                    continue;
                }
                if (CombatProtocol.TryParseTarget(line, out var combatTarget))
                {
                    inbox.Enqueue(NetworkEvent.CreateCombatTarget(combatTarget));
                    continue;
                }
                if (CombatProtocol.TryParseDamage(line, out var combatDamage))
                {
                    inbox.Enqueue(NetworkEvent.CreateCombatDamage(combatDamage));
                    continue;
                }
                if (CombatProtocol.TryParseDeath(line, out var combatDeath))
                {
                    inbox.Enqueue(NetworkEvent.CreateCombatDeath(combatDeath));
                    continue;
                }
                if (CombatProtocol.TryParseHp(line, out var combatHp))
                {
                    inbox.Enqueue(NetworkEvent.CreateCombatHp(combatHp));
                    continue;
                }
                if (CombatProtocol.TryParseRespawn(line, out var playerRespawn))
                {
                    inbox.Enqueue(NetworkEvent.CreatePlayerRespawn(playerRespawn));
                    continue;
                }
                if (CombatProtocol.TryParseCombatErr(line, out var combatErr))
                {
                    inbox.Enqueue(NetworkEvent.CreateCombatError(combatErr));
                    continue;
                }
                if (LootProtocol.TryParseSpawn(line, out var lootSpawn))
                {
                    inbox.Enqueue(NetworkEvent.CreateLootSpawn(lootSpawn));
                    continue;
                }
                if (LootProtocol.TryParsePublic(line, out var lootPublic))
                {
                    inbox.Enqueue(NetworkEvent.CreateLootPublic(lootPublic));
                    continue;
                }
                if (LootProtocol.TryParseDespawn(line, out var lootDespawn))
                {
                    inbox.Enqueue(NetworkEvent.CreateLootDespawn(lootDespawn));
                    continue;
                }
                if (InventoryProtocol.TryParseInventoryBegin(line, out var invBegin))
                {
                    inbox.Enqueue(NetworkEvent.CreateInventoryBegin(invBegin));
                    continue;
                }
                if (InventoryProtocol.TryParseInventoryItem(line, out var invItem))
                {
                    inbox.Enqueue(NetworkEvent.CreateInventoryItem(invItem));
                    continue;
                }
                if (InventoryProtocol.TryParseInventoryEnd(line, out var invEndCharId, out long invEndRev))
                {
                    inbox.Enqueue(NetworkEvent.CreateInventoryEnd(invEndCharId, invEndRev));
                    continue;
                }
                if (InventoryProtocol.TryParseInventoryDelta(line, out var invDelta))
                {
                    inbox.Enqueue(NetworkEvent.CreateInventoryDelta(invDelta));
                    continue;
                }
                if (InventoryProtocol.TryParsePickupOk(line, out var pickOk))
                {
                    inbox.Enqueue(NetworkEvent.CreatePickupOk(pickOk));
                    continue;
                }
                if (InventoryProtocol.TryParsePickupErr(line, out var pickErr))
                {
                    inbox.Enqueue(NetworkEvent.CreatePickupErr(pickErr));
                    continue;
                }
                if (line.StartsWith("POS ", StringComparison.Ordinal))
                {
                    snapshot = line;
                    inbox.Enqueue(NetworkEvent.CreateLegacyPos(line));
                    continue;
                }
                throw new FormatException("Unexpected message: " + line);
            }
        }
        catch (Exception e)
        {
            if (!stop.IsCancellationRequested)
                Report("Connection lost " + e.GetType().Name);
        }
        finally
        {
            connStop.Cancel();
            outboundSignal.Set();
            if (writerTask != null)
            {
                try { writerTask.Wait(1000); }
                catch { }
            }
            snapshot = null;
            ClearOutboundQueues();
            inbox.Enqueue(NetworkEvent.CreateDisconnected());
        }
    }

    private void Update() { if (finished) Application.Quit(); }

    private void OnApplicationQuit()
    {
        stop.Cancel();
        outboundSignal.Set();
    }
}
