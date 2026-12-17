using System.Collections.Concurrent;
using System.Threading.Channels;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Eternal.Server;
using Eternal.Server.Combat;
using Eternal.Server.Loot;
using Eternal.Server.Monsters;
using Eternal.Server.Persistence;
using Eternal.Server.Security;
using Eternal.Shared;
using static Eternal.Shared.Protocol;

var endpoint = Endpoint(args);
bool market = Array.IndexOf(args, "--market-slice") >= 0;
bool redweir = args.Contains(City.ModeFlag);
if (redweir && (Array.Exists(args, City.IsIncompatibleLaunchArgument) ||
    !args.Contains("--db") || !args.Contains("--port") ||
    !endpoint.Address.Equals(IPAddress.Loopback) || endpoint.Port == 47777 ||
    City.Active == null))
    throw new ArgumentException("Redweir requires authenticated local mode, dedicated database, explicit non-default port and pinned profile.");
if (market && !args.Contains("--db")) throw new ArgumentException("Supply a dedicated --db for the market preview");
bool allowLegacyUnauth = market || Array.IndexOf(args, "--allow-legacy-unauth") >= 0;
string dbPath = OptionValue(args, "--db", Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Data", "eternal-dev.db")));
int autosaveMs = ParsePositiveIntOption(args, "--autosave-ms", 5000);
int maxCharacterSlots = ParsePositiveIntOption(args, "--max-slots", AccountProtocol.DefaultMaxCharacterSlots);
int monsterSeed = ParseIntOption(args, "--monster-seed", 202607);
int? monsterIdleMs = ParseOptionalPositiveIntOption(args, "--monster-idle-ms");
int? monsterRespawnMs = ParseOptionalPositiveIntOption(args, "--monster-respawn-ms");
int attackIntervalMs = ParsePositiveIntOption(args, "--attack-interval-ms", 1000);
int monsterAttackIntervalMs = ParsePositiveIntOption(args, "--monster-attack-interval-ms", 1000);
int? lootSeed = ParseOptionalIntOption(args, "--loot-seed");
int lootLifetimeMs = ParsePositiveIntOption(args, "--loot-lifetime-ms", LootProtocol.DefaultLifetimeMs);
int? explicitLootProtectMs = ParseOptionalNonNegIntOption(args, "--loot-protect-ms");
int inventorySlots = ParsePositiveIntOption(args, "--inventory-slots", InventoryConstants.DefaultCapacity);
if (inventorySlots < InventoryConstants.MinCapacity || inventorySlots > InventoryConstants.MaxCapacity)
{
    Console.Error.WriteLine($"INVALID_ARGS --inventory-slots ({inventorySlots}) must be in [{InventoryConstants.MinCapacity}, {InventoryConstants.MaxCapacity}]");
    return 1;
}
int lootProtectMs = explicitLootProtectMs ?? (lootLifetimeMs >= LootProtocol.DefaultProtectionMs
    ? LootProtocol.DefaultProtectionMs
    : (lootLifetimeMs * 2) / 3);
if (lootProtectMs > lootLifetimeMs)
{
    Console.Error.WriteLine($"INVALID_ARGS --loot-protect-ms ({lootProtectMs}) cannot exceed --loot-lifetime-ms ({lootLifetimeMs})");
    return 1;
}

// Maintenance CLI commands: --backup <dest> or --restore <src>
string? backupTarget = OptionalOption(args, "--backup");
string? restoreSource = OptionalOption(args, "--restore");
if (backupTarget != null)
{
    try
    {
        var maintenanceStore = new SqlitePersistenceStore(dbPath, inventorySlots);
        maintenanceStore.InitializeAndMigrate();
        maintenanceStore.BackupTo(backupTarget);
        Log($"BACKUP_OK {Path.GetFullPath(backupTarget)}");
        return 0;
    }
    catch (Exception e)
    {
        Console.Error.WriteLine($"BACKUP_FAIL {e.Message}");
        return 1;
    }
}
if (restoreSource != null)
{
    try
    {
        SqlitePersistenceStore.RestoreFrom(restoreSource, dbPath);
        var verifyStore = new SqlitePersistenceStore(dbPath, inventorySlots);
        verifyStore.InitializeAndMigrate();
        Log($"RESTORE_OK {Path.GetFullPath(dbPath)} schema={verifyStore.SchemaVersion}");
        return 0;
    }
    catch (Exception e)
    {
        Console.Error.WriteLine($"RESTORE_FAIL {e.Message}");
        return 1;
    }
}

IPersistenceStore store = new SqlitePersistenceStore(dbPath, inventorySlots);
try
{
    store.InitializeAndMigrate();
    Log($"DB_READY provider={store.ProviderName} schema={store.SchemaVersion} path={dbPath}");
}
catch (Exception e)
{
    Console.Error.WriteLine($"DB_INIT_FAILED {e.Message}");
    return 1;
}

using var listener = new TcpListener(endpoint) { ExclusiveAddressUse = true };
using var shutdown = new CancellationTokenSource();
var rateLimiter = new LoginRateLimiter();
var entering = new ConcurrentDictionary<Guid, byte>();
var sessions = new ConcurrentDictionary<Guid, TcpClient>();
var workers = new List<Task>();

var monsterOptions = new MonsterManagerOptions
{
    Seed = monsterSeed,
    IdleMinSeconds = monsterIdleMs.HasValue ? monsterIdleMs.Value / 1000f : 1.5f,
    IdleMaxSeconds = monsterIdleMs.HasValue ? monsterIdleMs.Value / 1000f : 3.5f,
    RespawnDelayOverrideSeconds = monsterRespawnMs.HasValue ? monsterRespawnMs.Value / 1000f : null
};
var combatOptions = new CombatOptions
{
    PlayerAttackIntervalSeconds = attackIntervalMs / 1000f,
    MonsterAttackIntervalSeconds = monsterAttackIntervalMs / 1000f
};
var lootOptions = new LootOptions
{
    Seed = lootSeed,
    ProtectionMs = lootProtectMs,
    LifetimeMs = lootLifetimeMs
};
var serverMetrics = new ServerMetrics();

WorldState? worldRef = null;
// Transfers and combat snapshots share SQLite with rewards. A busy writer
// must not keep the tick from processing the next combat outcome.
var immediate = Channel.CreateBounded<CharacterPersistenceSnapshot>(512);
var lootPublic = Channel.CreateBounded<IReadOnlyList<Guid>>(512);
var lootExpiry = Channel.CreateBounded<IReadOnlyList<Guid>>(512);
void PersistImmediate(CharacterPersistenceSnapshot snap)
{
    try
    {
        store.SaveCharacterStateAndVitals(snap, DateTime.UtcNow);
        worldRef?.MarkPersisted(new[] { snap });
        Log($"PERSIST_IMMEDIATE char={snap.CharacterId:N} map={snap.MapId} pos=({snap.PosX:F4},{snap.PosZ:F4}) hp={snap.CurrentHp}");
    }
    catch (PersistenceException e)
    {
        Log($"PERSIST_ERROR immediate char={snap.CharacterId:N} {e.Message}");
    }
}
void PersistLootPublic(IReadOnlyList<Guid> ids)
{
    try
    {
        store.MarkWorldLootPublic(ids);
    }
    catch (PersistenceException e)
    {
        Log($"PERSIST_ERROR loot_public count={ids.Count} {e.Message}");
    }
}
void PersistLootExpiry(IReadOnlyList<Guid> ids)
{
    try
    {
        store.MarkWorldLootExpired(ids);
    }
    catch (PersistenceException e)
    {
        Log($"PERSIST_ERROR loot_expire count={ids.Count} {e.Message}");
    }
}
var world = new WorldState(Log, snap =>
{
    // Prefer backpressure over losing a snapshot if storage remains unavailable.
    if (!immediate.Writer.TryWrite(snap)) PersistImmediate(snap);
}, monsterOptions, combatOptions, serverMetrics, store, lootOptions, expiredIds =>
{
    if (!lootExpiry.Writer.TryWrite(expiredIds)) PersistLootExpiry(expiredIds);
}, publicIds =>
{
    if (!lootPublic.Writer.TryWrite(publicIds)) PersistLootPublic(publicIds);
});
worldRef = world;
var immediateLoop = Task.Run(async () =>
{
    await foreach (var snap in immediate.Reader.ReadAllAsync()) PersistImmediate(snap);
});
var lootPublicLoop = Task.Run(async () =>
{
    await foreach (var batch in lootPublic.Reader.ReadAllAsync()) PersistLootPublic(batch);
});
var lootExpiryLoop = Task.Run(async () =>
{
    await foreach (var batch in lootExpiry.Reader.ReadAllAsync()) PersistLootExpiry(batch);
});

Console.CancelKeyPress += (_, e) => { e.Cancel = true; shutdown.Cancel(); };
try { listener.Start(); }
catch (SocketException e) { Console.Error.WriteLine($"BIND_FAILED {e.SocketErrorCode}"); return 1; }
Log($"LISTEN {endpoint} mode={(allowLegacyUnauth ? "LEGACY_TEST" : "AUTH_ENFORCED")} monsters={world.ActiveMonsterCount} loot={world.ActiveLootCount} seed={monsterSeed} lootSeed={(lootSeed.HasValue ? lootSeed.Value.ToString(CultureInfo.InvariantCulture) : "csprng")} lootProtectMs={lootProtectMs} lootLifetimeMs={lootLifetimeMs} invSlots={inventorySlots}");

if (Console.IsInputRedirected)
{
    _ = Task.Run(() =>
    {
        string? line;
        while ((line = Console.ReadLine()) != null)
        {
            if (line == "stop")
            {
                shutdown.Cancel();
                break;
            }
            if (line == "metrics")
            {
                Log(world.FormatMetricsSummary());
                continue;
            }
            if (line.StartsWith("mdespawn ", StringComparison.Ordinal))
            {
                if (int.TryParse(line.Substring(9).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int mid))
                    world.TryAdminDespawnMonster(mid);
                continue;
            }
            if (line.StartsWith("mspawn ", StringComparison.Ordinal))
            {
                world.TryAdminSpawnSlot(line.Substring(7).Trim());
                continue;
            }
            if (line.StartsWith("mpush ", StringComparison.Ordinal))
            {
                var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (p.Length == 4 &&
                    int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out int mid) &&
                    float.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float mx) &&
                    float.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float mz))
                {
                    world.TryAdminDisplaceMonster(mid, mx, mz);
                }
                continue;
            }
            if (line.StartsWith("backup ", StringComparison.Ordinal))
            {
                string dest = line.Substring(7).Trim();
                try
                {
                    var dirty = world.CollectPersistenceStates(dirtyOnly: true);
                    if (dirty.Count > 0)
                    {
                        store.SaveCharactersAndVitalsBatch(dirty, DateTime.UtcNow);
                        world.MarkPersisted(dirty);
                    }
                    store.BackupTo(dest);
                    Log($"BACKUP_OK {Path.GetFullPath(dest)}");
                }
                catch (Exception e)
                {
                    Log($"BACKUP_FAIL {e.Message}");
                }
            }
        }
    });
}

var tickLoop = Task.Run(async () =>
{
    using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(TickIntervalMs));
    try
    {
        while (await timer.WaitForNextTickAsync(shutdown.Token))
            world.StepTick();
    }
    catch (OperationCanceledException) { }
});

var autosaveLoop = Task.Run(async () =>
{
    using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(autosaveMs));
    try
    {
        while (await timer.WaitForNextTickAsync(shutdown.Token))
        {
            var dirty = world.CollectPersistenceStates(dirtyOnly: true);
            if (dirty.Count == 0) continue;
            try
            {
                int saved = store.SaveCharactersAndVitalsBatch(dirty, DateTime.UtcNow);
                world.MarkPersisted(dirty);
                Log($"AUTOSAVE count={saved}");
            }
            catch (PersistenceException e)
            {
                Log($"PERSIST_ERROR autosave {e.Message}");
            }
        }
    }
    catch (OperationCanceledException) { }
});

try
{
    while (!shutdown.IsCancellationRequested)
    {
        var peer = await listener.AcceptTcpClientAsync(shutdown.Token);
        peer.NoDelay = true;
        workers.RemoveAll(t => t.IsCompleted);
        if (workers.Count >= 16) { peer.Dispose(); continue; }
        workers.Add(Task.Run(() => Serve(peer)));
    }
}
catch (OperationCanceledException) when (shutdown.IsCancellationRequested) { }
finally
{
    listener.Stop();
    // Flush all active characters prior to tearing down workers so graceful shutdown persists final positions.
    try
    {
        var activeStates = world.CollectPersistenceStates(dirtyOnly: false);
        int saved = store.SaveCharactersAndVitalsBatch(activeStates, DateTime.UtcNow);
        world.MarkPersisted(activeStates);
        Log($"PERSIST_SHUTDOWN saved={saved}");
    }
    catch (PersistenceException e)
    {
        Log($"PERSIST_ERROR shutdown {e.Message}");
    }

    await Task.WhenAll(workers);
    await tickLoop;
    await autosaveLoop;
    await world.WaitPendingRewardsAsync();
    immediate.Writer.TryComplete();
    await immediateLoop;
    lootPublic.Writer.TryComplete();
    await lootPublicLoop;
    lootExpiry.Writer.TryComplete();
    await lootExpiryLoop;

    try { store.Checkpoint(); }
    catch (PersistenceException e) { Log($"PERSIST_ERROR checkpoint {e.Message}"); }

    Log(world.FormatMetricsSummary());
    Log($"STOP active={sessions.Count}");
}
return 0;

async Task Serve(TcpClient peer)
{
    using var connection = peer;
    using var sessionStop = CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token);
    using var cancellation = sessionStop.Token.Register(peer.Dispose);
    Guid id = Guid.NewGuid();
    string remoteIp = (peer.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "127.0.0.1";

    AccountRecord? authAccount = null;
    Guid? selectedCharacterId = null;
    Player? inWorldPlayer = null;
    Task? writerTask = null;
    string disconnectReason = WorldProtocol.ReasonLost;

    try
    {
        var stream = peer.GetStream();

        void SendLine(string line)
        {
            if (inWorldPlayer != null && inWorldPlayer.SyncEnabled)
                inWorldPlayer.Enqueue(line);
            else
                Send(stream, line);
        }

        void Reject(string error)
        {
            Log($"REJECT {error}");
            SendLine(error);
        }

        async Task LeaveWorldAndPersistAsync(string reason)
        {
            if (inWorldPlayer == null) return;
            var departingPlayer = inWorldPlayer;
            var departingWriter = writerTask;
            inWorldPlayer = null;
            writerTask = null;

            bool detached = world.DetachSession(
                id,
                reason,
                keepCharacterLocked: true,
                completeOutboundChannel: true,
                out int entityId,
                out var persistSnap,
                out int worldActive);

            await departingPlayer.PendingRewards;
            if (departingWriter != null)
            {
                try { await departingWriter; }
                catch { }
            }

            if (detached && persistSnap.HasValue)
            {
                var snap = persistSnap.Value;
                try
                {
                    store.SaveCharacterStateAndVitals(snap, DateTime.UtcNow);
                    Log($"PERSIST_LEAVE char={snap.CharacterId:N} entity={entityId} map={snap.MapId} pos=({snap.PosX:F4},{snap.PosZ:F4}) hp={snap.CurrentHp} reason={reason} worldActive={worldActive}");
                }
                catch (PersistenceException e)
                {
                    Log($"PERSIST_ERROR leave char={snap.CharacterId:N} {e.Message}");
                }
                finally
                {
                    world.ReleaseCharacterLock(snap.CharacterId);
                }
            }
            else if (detached)
            {
                Log($"WORLD_DETACH {id:N} entity={entityId} reason={reason} worldActive={worldActive}");
            }
        }

        try
        {
            string hello = Read(stream, HandshakeMs);
            if (hello != Hello)
            {
                Reject(hello.StartsWith("HELLO ", StringComparison.Ordinal) &&
                    uint.TryParse(hello.AsSpan(6), NumberStyles.None, null, out _)
                    ? WrongVersion : Invalid);
                return;
            }

            if (!sessions.TryAdd(id, peer)) throw new InvalidOperationException();
            Send(stream, Welcome + id.ToString("N"));

            if (allowLegacyUnauth)
            {
                inWorldPlayer = world.AddLegacySession(id, () => sessionStop.Cancel(), out int worldActive, market);
                Log($"CONNECTED {id:N} entity={inWorldPlayer.EntityId} active={sessions.Count} worldActive={worldActive} legacy=1");
            }
            else
            {
                Log($"CONNECTED {id:N} active={sessions.Count}");
            }

            while (!sessionStop.IsCancellationRequested)
            {
                string message = Read(stream, IdleMs);

                if (message == Bye)
                {
                    disconnectReason = WorldProtocol.ReasonDisconnect;
                    SendLine(Bye);
                    return;
                }

                if (message == Ping)
                {
                    SendLine(Pong);
                    Log($"PONG {id:N}");
                    continue;
                }

                // Legacy regression mode only (strictly disabled by default).
                if (allowLegacyUnauth && authAccount == null && inWorldPlayer != null)
                {
                    if (message == Sync)
                    {
                        if (writerTask == null)
                        {
                            var reader = inWorldPlayer.Outbound.Reader;
                            writerTask = Task.Run(() => WriteLoopAsync(stream, reader, sessionStop.Token));
                        }
                        world.EnableSync(id);
                        Log($"SYNC {id:N} entity={inWorldPlayer.EntityId}");
                        continue;
                    }
                    if (message.StartsWith("SYNC ", StringComparison.Ordinal))
                    {
                        disconnectReason = WorldProtocol.ReasonInvalid;
                        Reject(uint.TryParse(message.AsSpan(5), NumberStyles.None, null, out _) ? WrongVersion : Invalid);
                        return;
                    }
                    if (message == Snapshot)
                    {
                        if (!inWorldPlayer.SyncEnabled)
                        {
                            disconnectReason = WorldProtocol.ReasonInvalid;
                            Reject(Invalid);
                            return;
                        }
                        world.SendSnapshot(id);
                        continue;
                    }
                    if (message == State)
                    {
                        if (inWorldPlayer.SyncEnabled)
                        {
                            var pos = world.GetPosLine(id);
                            if (pos != null) inWorldPlayer.Enqueue(pos);
                        }
                        else
                        {
                            Send(stream, world.HandleBaseStateOrMove(id, message));
                        }
                        continue;
                    }
                    if (message.StartsWith("MOVE ", StringComparison.Ordinal))
                    {
                        if (inWorldPlayer.SyncEnabled)
                            world.HandleSyncMove(id, message);
                        else
                            Send(stream, world.HandleBaseStateOrMove(id, message));
                        continue;
                    }
                    disconnectReason = WorldProtocol.ReasonInvalid;
                    Reject(Invalid);
                    return;
                }

                // === AUTH-ENFORCED MODE ===
                // State 1: Unauthenticated
                if (authAccount == null)
                {
                    if (message.StartsWith(AccountProtocol.RegisterVerb + " ", StringComparison.Ordinal))
                    {
                        var parts = message.Split(' ');
                        if (parts.Length != 3 || !AccountProtocol.IsValidIdentifier(parts[1]) || !AccountProtocol.IsValidPassword(parts[2]))
                        {
                            Send(stream, AccountProtocol.FormatAuthErr(AccountProtocol.ErrInvalid));
                            continue;
                        }
                        string username = parts[1];
                        if (rateLimiter.IsBlocked(remoteIp, username))
                        {
                            Log($"REGISTER_RATE_LIMIT {id:N} user={username}");
                            Send(stream, AccountProtocol.FormatAuthErr(AccountProtocol.ErrRateLimit));
                            continue;
                        }
                        try
                        {
                            string hash = PasswordHasher.Hash(parts[2]);
                            authAccount = store.CreateAccount(username, hash, DateTime.UtcNow);
                            selectedCharacterId = null;
                            rateLimiter.ClearUser(username);
                            Log($"REGISTER_OK {id:N} account={authAccount.AccountId:N} user={authAccount.Username}");
                            Send(stream, AccountProtocol.FormatAuthOk(authAccount.AccountId, authAccount.Username));
                        }
                        catch (PersistenceException e) when (e.Conflict == PersistenceConflict.DuplicateUsername)
                        {
                            rateLimiter.RecordFailure(remoteIp, username);
                            Log($"REGISTER_DUP {id:N} user={username}");
                            Send(stream, AccountProtocol.FormatAuthErr(AccountProtocol.ErrExists));
                        }
                        catch (PersistenceException e)
                        {
                            Log($"PERSIST_ERROR register {id:N} {e.Message}");
                            Send(stream, AccountProtocol.FormatAuthErr(AccountProtocol.ErrStorage));
                        }
                        continue;
                    }

                    if (message.StartsWith(AccountProtocol.LoginVerb + " ", StringComparison.Ordinal))
                    {
                        var parts = message.Split(' ');
                        if (parts.Length != 3 || !AccountProtocol.IsValidIdentifier(parts[1]) || !AccountProtocol.IsValidPassword(parts[2]))
                        {
                            Send(stream, AccountProtocol.FormatAuthErr(AccountProtocol.ErrInvalid));
                            continue;
                        }
                        string username = parts[1];
                        if (rateLimiter.IsBlocked(remoteIp, username))
                        {
                            Log($"LOGIN_RATE_LIMIT {id:N} user={username}");
                            Send(stream, AccountProtocol.FormatAuthErr(AccountProtocol.ErrRateLimit));
                            continue;
                        }
                        try
                        {
                            var found = store.FindAccountByUsername(username);
                            if (found == null || !PasswordHasher.Verify(parts[2], found.PasswordHash))
                            {
                                rateLimiter.RecordFailure(remoteIp, username);
                                Log($"LOGIN_FAIL {id:N} user={username}");
                                Send(stream, AccountProtocol.FormatAuthErr(AccountProtocol.ErrCredentials));
                                continue;
                            }
                            DateTime now = DateTime.UtcNow;
                            store.UpdateAccountLastLogin(found.AccountId, now);
                            authAccount = found with { LastLoginUtc = now };
                            selectedCharacterId = null;
                            rateLimiter.ClearUser(username);
                            Log($"LOGIN_OK {id:N} account={authAccount.AccountId:N} user={authAccount.Username}");
                            Send(stream, AccountProtocol.FormatAuthOk(authAccount.AccountId, authAccount.Username));
                        }
                        catch (PersistenceException e)
                        {
                            Log($"PERSIST_ERROR login {id:N} {e.Message}");
                            Send(stream, AccountProtocol.FormatAuthErr(AccountProtocol.ErrStorage));
                        }
                        continue;
                    }

                    // Explicitly block legacy/gameplay/character commands when unauthenticated.
                    if (message == State ||
                        message == Sync ||
                        message == Snapshot ||
                        message == "GET_EXP" || message == StatsProtocol.GetStatsVerb ||
                        StatsProtocol.IsForbiddenClientStatMutation(message) ||
                        MonsterProtocol.IsForbiddenClientMonsterCommand(message) ||
                        CombatProtocol.IsForbiddenClientCombatMutation(message) ||
                        LootProtocol.IsForbiddenClientLootCommand(message) ||
                        InventoryProtocol.IsForbiddenClientInventoryMutation(message) ||
                        message == InventoryProtocol.GetInventoryVerb ||
                        message.StartsWith(InventoryProtocol.PickupVerb + " ", StringComparison.Ordinal) ||
                        message == CombatProtocol.CancelAttackVerb ||
                        message == CombatProtocol.RespawnVerb ||
                        message.StartsWith(CombatProtocol.AttackVerb + " ", StringComparison.Ordinal) ||
                        message == AccountProtocol.CharListVerb ||
                        message == AccountProtocol.EnterWorldVerb ||
                        message == AccountProtocol.LeaveWorldVerb ||
                        message == AccountProtocol.LogoutVerb ||
                        message.StartsWith("MOVE ", StringComparison.Ordinal) ||
                        message.StartsWith("SYNC ", StringComparison.Ordinal) ||
                        message.StartsWith("CHAR_", StringComparison.Ordinal) ||
                        message.StartsWith(AccountProtocol.EnterWorldVerb + " ", StringComparison.Ordinal))
                    {
                        Log($"AUTH_BLOCK {id:N}");
                        Send(stream, AuthRequired);
                        continue;
                    }

                    disconnectReason = WorldProtocol.ReasonInvalid;
                    Reject(Invalid);
                    return;
                }

                // State 2: Authenticated Lobby (not in world)
                if (inWorldPlayer == null)
                {
                    if (message == AccountProtocol.LogoutVerb)
                    {
                        Log($"LOGOUT {id:N} account={authAccount.AccountId:N}");
                        authAccount = null;
                        selectedCharacterId = null;
                        Send(stream, AccountProtocol.LogoutOk);
                        continue;
                    }

                    if (message == AccountProtocol.CharListVerb)
                    {
                        try
                        {
                            var chars = store.ListCharactersByAccount(authAccount.AccountId);
                            Send(stream, AccountProtocol.FormatCharListBegin(chars.Count, maxCharacterSlots));
                            foreach (var ch in chars)
                                Send(stream, AccountProtocol.FormatCharItem(ch.CharacterId, ch.Name, RedweirCitySave.WireName(ch.MapId), ch.PosX, ch.PosZ));
                            Send(stream, AccountProtocol.FormatCharListEnd(chars.Count));
                        }
                        catch (PersistenceException e)
                        {
                            Log($"PERSIST_ERROR char_list {id:N} {e.Message}");
                            Send(stream, AccountProtocol.FormatCharErr(AccountProtocol.ErrStorage));
                        }
                        continue;
                    }

                    if (message.StartsWith(AccountProtocol.CharCreateVerb + " ", StringComparison.Ordinal))
                    {
                        var parts = message.Split(' ');
                        if (parts.Length != 2 || !AccountProtocol.IsValidIdentifier(parts[1]))
                        {
                            Send(stream, AccountProtocol.FormatCharErr(AccountProtocol.ErrInvalid));
                            continue;
                        }
                        try
                        {
                            var startMap = Map.All[redweir ? City.Name : "Map_A"];
                            var created = store.CreateCharacter(
                                authAccount.AccountId,
                                parts[1],
                                startMap.Id,
                                startMap.Spawn.X,
                                startMap.Spawn.Y,
                                maxCharacterSlots,
                                DateTime.UtcNow);
                            selectedCharacterId = created.CharacterId;
                            Log($"CHAR_CREATED {id:N} account={authAccount.AccountId:N} char={created.CharacterId:N} name={created.Name}");
                            Send(stream, AccountProtocol.FormatCharCreated(created.CharacterId, created.Name, RedweirCitySave.WireName(created.MapId), created.PosX, created.PosZ));
                        }
                        catch (PersistenceException e) when (e.Conflict == PersistenceConflict.DuplicateCharacterName)
                        {
                            Send(stream, AccountProtocol.FormatCharErr(AccountProtocol.ErrExists));
                        }
                        catch (PersistenceException e) when (e.Conflict == PersistenceConflict.SlotLimitReached)
                        {
                            Send(stream, AccountProtocol.FormatCharErr(AccountProtocol.ErrSlots));
                        }
                        catch (PersistenceException e)
                        {
                            Log($"PERSIST_ERROR char_create {id:N} {e.Message}");
                            Send(stream, AccountProtocol.FormatCharErr(AccountProtocol.ErrStorage));
                        }
                        continue;
                    }

                    if (message.StartsWith(AccountProtocol.CharSelectVerb + " ", StringComparison.Ordinal))
                    {
                        var parts = message.Split(' ');
                        if (parts.Length != 2 || !Guid.TryParseExact(parts[1], "N", out Guid cid))
                        {
                            Send(stream, AccountProtocol.FormatCharErr(AccountProtocol.ErrInvalid));
                            continue;
                        }
                        try
                        {
                            var ch = store.FindCharacterById(cid);
                            if (ch == null || ch.AccountId != authAccount.AccountId)
                            {
                                Log($"AUTHZ_DENY select {id:N} account={authAccount.AccountId:N} char={cid:N}");
                                Send(stream, AccountProtocol.FormatCharErr(AccountProtocol.ErrUnauthorized));
                                continue;
                            }
                            if (world.IsCharacterLocked(cid))
                            {
                                Send(stream, AccountProtocol.FormatCharErr(AccountProtocol.ErrInUse));
                                continue;
                            }
                            selectedCharacterId = ch.CharacterId;
                            Send(stream, AccountProtocol.FormatCharSelected(ch.CharacterId, ch.Name, RedweirCitySave.WireName(ch.MapId), ch.PosX, ch.PosZ));
                        }
                        catch (PersistenceException e)
                        {
                            Log($"PERSIST_ERROR char_select {id:N} {e.Message}");
                            Send(stream, AccountProtocol.FormatCharErr(AccountProtocol.ErrStorage));
                        }
                        continue;
                    }

                    if (message == AccountProtocol.EnterWorldVerb ||
                        message.StartsWith(AccountProtocol.EnterWorldVerb + " ", StringComparison.Ordinal))
                    {
                        Guid targetCharId;
                        if (message == AccountProtocol.EnterWorldVerb)
                        {
                            if (!selectedCharacterId.HasValue)
                            {
                                Send(stream, AccountProtocol.FormatCharErr(AccountProtocol.ErrNotSelected));
                                continue;
                            }
                            targetCharId = selectedCharacterId.Value;
                        }
                        else
                        {
                            var parts = message.Split(' ');
                            if (parts.Length != 2 || !Guid.TryParseExact(parts[1], "N", out targetCharId))
                            {
                                Send(stream, AccountProtocol.FormatCharErr(AccountProtocol.ErrInvalid));
                                continue;
                            }
                        }

                        // Serialize the read through admission so a competing login cannot
                        // resume with a snapshot taken before another session earned EXP.
                        if (!entering.TryAdd(targetCharId, 0))
                        {
                            Send(stream, AccountProtocol.FormatCharErr(AccountProtocol.ErrInUse));
                            continue;
                        }
                        try
                        {
                            var ch = store.FindCharacterById(targetCharId);
                            if (ch == null || ch.AccountId != authAccount.AccountId)
                            {
                                Log($"AUTHZ_DENY enter {id:N} account={authAccount.AccountId:N} char={targetCharId:N}");
                                Send(stream, AccountProtocol.FormatCharErr(AccountProtocol.ErrUnauthorized));
                                continue;
                            }

                            DateTime nowUtc = DateTime.UtcNow;
                            if (world.IsCharacterLocked(ch.CharacterId))
                            {
                                Send(stream, AccountProtocol.FormatCharErr(AccountProtocol.ErrInUse));
                                continue;
                            }
                            await world.BeginProgressLoad(targetCharId);
                            // Re-read position after the previous character lock was released.
                            ch = store.FindCharacterById(targetCharId) ?? throw new PersistenceException("Missing character");
                            if (!RedweirCitySave.CanEnter(ch.MapId))
                            {
                                Send(stream, AccountProtocol.FormatCharErr(AccountProtocol.ErrStorage));
                                continue;
                            }
                            var rawStats = store.FindCharacterStats(ch.CharacterId)
                                           ?? StatsValidator.CreateDefaultRecord(ch.CharacterId, nowUtc);
                            var statsSnapshot = StatsValidator.ValidateAndBuild(rawStats, nowUtc, out var cleanStats, out bool statsSanitized);
                            if (statsSanitized || store.FindCharacterStats(ch.CharacterId) == null)
                            {
                                store.SaveCharacterStats(cleanStats);
                                if (statsSanitized)
                                    Log($"SANITIZE_STATS char={ch.CharacterId:N} lv={cleanStats.Level} hp={cleanStats.CurrentHp}/{statsSnapshot.MaxHp} sp={cleanStats.CurrentSp}/{statsSnapshot.MaxSp}");
                            }
                            var inventorySnapshot = store.LoadCharacterInventory(ch.CharacterId);

                            if (!world.TryAddPersistentSession(
                                    id,
                                    authAccount.AccountId,
                                    ch.CharacterId,
                                    ch.Name,
                                    ch.MapId,
                                    ch.PosX,
                                    ch.PosZ,
                                    statsSnapshot, cleanStats.Exp,
                                    () => sessionStop.Cancel(),
                                    out var entered,
                                    out int worldActive,
                                    out bool sanitized,
                                    inventorySnapshot) ||
                                entered == null)
                            {
                                Log($"CHAR_IN_USE {id:N} char={ch.CharacterId:N}");
                                Send(stream, AccountProtocol.FormatCharErr(AccountProtocol.ErrInUse));
                                continue;
                            }

                            try
                            {
                                store.SaveCharacterState(ch.CharacterId, entered.Map.Id, entered.Position.X, entered.Position.Y, DateTime.UtcNow);
                                entered.MarkPersisted(entered.Map.Id, entered.Position);
                            }
                            catch (PersistenceException e)
                            {
                                Log($"PERSIST_ERROR enter_login_stamp char={ch.CharacterId:N} {e.Message}");
                                world.DetachSession(id, WorldProtocol.ReasonLost, keepCharacterLocked: false, completeOutboundChannel: true, out _, out _, out _);
                                Send(stream, AccountProtocol.FormatCharErr(AccountProtocol.ErrStorage));
                                continue;
                            }

                            selectedCharacterId = ch.CharacterId;
                            inWorldPlayer = entered;
                            var reader = inWorldPlayer.Outbound.Reader;
                            writerTask = Task.Run(() => WriteLoopAsync(stream, reader, sessionStop.Token));
                            Log($"ENTER_WORLD {id:N} account={authAccount.AccountId:N} char={ch.CharacterId:N} entity={inWorldPlayer.EntityId} map={inWorldPlayer.Map.Id} sanitized={sanitized} worldActive={worldActive}");
                        }
                        catch (PersistenceException e)
                        {
                            Log($"PERSIST_ERROR enter_world {id:N} {e.Message}");
                            Send(stream, AccountProtocol.FormatCharErr(AccountProtocol.ErrStorage));
                        }
                        finally
                        {
                            world.EndProgressLoad(targetCharId);
                            entering.TryRemove(targetCharId, out _);
                        }
                        continue;
                    }

                    if (StatsProtocol.IsForbiddenClientStatMutation(message))
                    {
                        Log($"AUTHZ_DENY stat_modify {id:N} account={authAccount.AccountId:N}");
                        Send(stream, Unauthorized);
                        continue;
                    }

                    if (MonsterProtocol.IsForbiddenClientMonsterCommand(message))
                    {
                        Log($"AUTHZ_DENY monster_cmd {id:N} account={authAccount.AccountId:N}");
                        Send(stream, Unauthorized);
                        continue;
                    }

                    if (CombatProtocol.IsForbiddenClientCombatMutation(message))
                    {
                        Log($"AUTHZ_DENY combat_cmd {id:N} account={authAccount.AccountId:N}");
                        Send(stream, Unauthorized);
                        continue;
                    }

                    if (LootProtocol.IsForbiddenClientLootCommand(message))
                    {
                        Log($"AUTHZ_DENY loot_cmd {id:N} account={authAccount.AccountId:N}");
                        Send(stream, Unauthorized);
                        continue;
                    }

                    if (InventoryProtocol.IsForbiddenClientInventoryMutation(message))
                    {
                        Log($"AUTHZ_DENY inv_cmd {id:N} account={authAccount.AccountId:N}");
                        Send(stream, Unauthorized);
                        continue;
                    }

                    if (message == State || message == Snapshot || message == Sync ||
                        message == "GET_EXP" || message == StatsProtocol.GetStatsVerb ||
                        message == InventoryProtocol.GetInventoryVerb ||
                        message == CombatProtocol.CancelAttackVerb ||
                        message == CombatProtocol.RespawnVerb ||
                        message.StartsWith(InventoryProtocol.PickupVerb + " ", StringComparison.Ordinal) ||
                        message.StartsWith(CombatProtocol.AttackVerb + " ", StringComparison.Ordinal) ||
                        message.StartsWith("MOVE ", StringComparison.Ordinal))
                    {
                        Send(stream, NotInWorld);
                        continue;
                    }

                    disconnectReason = WorldProtocol.ReasonInvalid;
                    Reject(Invalid);
                    return;
                }

                // State 3: Authenticated In-World
                if (message == AccountProtocol.LeaveWorldVerb)
                {
                    await LeaveWorldAndPersistAsync(WorldProtocol.ReasonDisconnect);
                    Send(stream, AccountProtocol.WorldLeft);
                    continue;
                }

                if (message == AccountProtocol.LogoutVerb)
                {
                    await LeaveWorldAndPersistAsync(WorldProtocol.ReasonDisconnect);
                    Log($"LOGOUT {id:N} account={authAccount.AccountId:N}");
                    authAccount = null;
                    selectedCharacterId = null;
                    Send(stream, AccountProtocol.LogoutOk);
                    continue;
                }

                if (message == "GET_EXP")
                {
                    world.SubscribeProgress(id);
                    continue;
                }
                if (message == StatsProtocol.GetStatsVerb)
                {
                    if (inWorldPlayer.Stats != null)
                        inWorldPlayer.Enqueue(StatsProtocol.FormatStats(inWorldPlayer.Stats));
                    continue;
                }

                if (StatsProtocol.IsForbiddenClientStatMutation(message))
                {
                    Log($"AUTHZ_DENY stat_modify {id:N} account={authAccount.AccountId:N} char={inWorldPlayer.CharacterId:N}");
                    inWorldPlayer.Enqueue(Unauthorized);
                    continue;
                }

                if (MonsterProtocol.IsForbiddenClientMonsterCommand(message))
                {
                    Log($"AUTHZ_DENY monster_cmd {id:N} account={authAccount.AccountId:N} char={inWorldPlayer.CharacterId:N}");
                    inWorldPlayer.Enqueue(Unauthorized);
                    continue;
                }

                if (CombatProtocol.IsForbiddenClientCombatMutation(message))
                {
                    Log($"AUTHZ_DENY combat_cmd {id:N} account={authAccount.AccountId:N} char={inWorldPlayer.CharacterId:N}");
                    inWorldPlayer.Enqueue(Unauthorized);
                    continue;
                }

                if (LootProtocol.IsForbiddenClientLootCommand(message))
                {
                    Log($"AUTHZ_DENY loot_cmd {id:N} account={authAccount.AccountId:N} char={inWorldPlayer.CharacterId:N}");
                    inWorldPlayer.Enqueue(Unauthorized);
                    continue;
                }

                if (InventoryProtocol.IsForbiddenClientInventoryMutation(message))
                {
                    Log($"AUTHZ_DENY inv_cmd {id:N} account={authAccount.AccountId:N} char={inWorldPlayer.CharacterId:N}");
                    inWorldPlayer.Enqueue(Unauthorized);
                    continue;
                }

                if (message == InventoryProtocol.GetInventoryVerb)
                {
                    world.HandleGetInventory(id);
                    continue;
                }

                if (message == InventoryProtocol.PickupVerb ||
                    message.StartsWith(InventoryProtocol.PickupVerb + " ", StringComparison.Ordinal))
                {
                    world.HandlePickupLoot(id, message);
                    continue;
                }

                if (message.StartsWith(CombatProtocol.AttackVerb + " ", StringComparison.Ordinal))
                {
                    world.HandleAttackIntent(id, message);
                    continue;
                }

                if (message == CombatProtocol.CancelAttackVerb)
                {
                    world.HandleCancelAttack(id);
                    continue;
                }

                if (message == CombatProtocol.RespawnVerb)
                {
                    await inWorldPlayer.PendingRewards;
                    world.TryRespawnPlayer(id, snap =>
                    {
                        try
                        {
                            store.SaveCharacterStateAndVitals(snap, DateTime.UtcNow);
                            return true;
                        }
                        catch (PersistenceException e)
                        {
                            Log($"PERSIST_ERROR respawn char={snap.CharacterId:N} {e.Message}");
                            return false;
                        }
                    }, out _);
                    continue;
                }

                if (message == Snapshot)
                {
                    world.SendSnapshot(id);
                    continue;
                }

                if (message == State)
                {
                    var pos = world.GetPosLine(id);
                    if (pos != null) inWorldPlayer.Enqueue(pos);
                    continue;
                }

                if (message.StartsWith("MOVE ", StringComparison.Ordinal))
                {
                    world.HandleSyncMove(id, message);
                    continue;
                }

                disconnectReason = WorldProtocol.ReasonInvalid;
                Reject(Invalid);
                return;
            }
        }
        catch (InvalidDataException e)
        {
            disconnectReason = WorldProtocol.ReasonInvalid;
            Reject(e.Message);
        }
        catch (TimeoutException)
        {
            disconnectReason = WorldProtocol.ReasonTimeout;
            Reject(Eternal.Shared.Protocol.Timeout);
        }
    }
    catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException or EndOfStreamException ||
                              shutdown.IsCancellationRequested)
    {
        Log($"CLOSED {id:N} {e.GetType().Name}");
    }
    finally
    {
        if (inWorldPlayer != null)
        {
            bool detached = world.DetachSession(
                id,
                disconnectReason,
                keepCharacterLocked: true,
                completeOutboundChannel: true,
                out int entityId,
                out var persistSnap,
                out int worldActive);

            await inWorldPlayer.PendingRewards;
            if (writerTask != null)
            {
                try { await writerTask; }
                catch { }
            }

            if (detached && persistSnap.HasValue)
            {
                var snap = persistSnap.Value;
                try
                {
                    store.SaveCharacterStateAndVitals(snap, DateTime.UtcNow);
                    Log($"PERSIST_DISCONNECT char={snap.CharacterId:N} entity={entityId} map={snap.MapId} pos=({snap.PosX:F4},{snap.PosZ:F4}) hp={snap.CurrentHp} reason={disconnectReason} worldActive={worldActive}");
                }
                catch (PersistenceException e)
                {
                    Log($"PERSIST_ERROR disconnect char={snap.CharacterId:N} {e.Message}");
                }
                finally
                {
                    world.ReleaseCharacterLock(snap.CharacterId);
                }
            }
        }
        else if (writerTask != null)
        {
            try { await writerTask; }
            catch { }
        }

        if (sessions.TryRemove(id, out _))
            Log($"DISCONNECTED {id:N} reason={disconnectReason} active={sessions.Count}");
    }
}

static async Task WriteLoopAsync(NetworkStream stream, System.Threading.Channels.ChannelReader<string> reader, CancellationToken token)
{
    try
    {
        while (await reader.WaitToReadAsync(token))
        {
            while (reader.TryRead(out string? line))
                Send(stream, line);
        }
    }
    catch (Exception) when (token.IsCancellationRequested) { }
    catch (IOException) { }
    catch (ObjectDisposedException) { }
}

static string OptionValue(string[] argv, string key, string fallback)
{
    int i = Array.IndexOf(argv, key);
    if (i < 0) return fallback;
    if (i + 1 >= argv.Length) throw new ArgumentException(key);
    return argv[i + 1];
}

static string? OptionalOption(string[] argv, string key)
{
    int i = Array.IndexOf(argv, key);
    if (i < 0) return null;
    if (i + 1 >= argv.Length) throw new ArgumentException(key);
    return argv[i + 1];
}

static int ParsePositiveIntOption(string[] argv, string key, int fallback)
{
    string? raw = OptionalOption(argv, key);
    if (raw == null) return fallback;
    if (!int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out int v) || v <= 0)
        throw new ArgumentException($"Expected positive integer for {key}.");
    return v;
}

static int? ParseOptionalPositiveIntOption(string[] argv, string key)
{
    string? raw = OptionalOption(argv, key);
    if (raw == null) return null;
    if (!int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out int v) || v <= 0)
        throw new ArgumentException($"Expected positive integer for {key}.");
    return v;
}

static int ParseIntOption(string[] argv, string key, int fallback)
{
    string? raw = OptionalOption(argv, key);
    if (raw == null) return fallback;
    if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
        throw new ArgumentException($"Expected integer for {key}.");
    return v;
}

static int? ParseOptionalIntOption(string[] argv, string key)
{
    string? raw = OptionalOption(argv, key);
    if (raw == null) return null;
    if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
        throw new ArgumentException($"Expected integer for {key}.");
    return v;
}

static int? ParseOptionalNonNegIntOption(string[] argv, string key)
{
    string? raw = OptionalOption(argv, key);
    if (raw == null) return null;
    if (!int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out int v) || v < 0)
        throw new ArgumentException($"Expected non-negative integer for {key}.");
    return v;
}

static void Log(string message) => Console.WriteLine($"{DateTime.UtcNow:O} {message}");
