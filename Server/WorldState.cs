using System.Collections.Concurrent;
using System.Diagnostics;
using System.Numerics;
using Eternal.Server;
using Eternal.Server.Combat;
using Eternal.Server.Loot;
using Eternal.Server.Monsters;
using Eternal.Server.Persistence;
using Eternal.Shared;

// Server-authoritative world state owning all in-world entities, combat, monsters, map memberships, and tick updates.
internal sealed partial class WorldState
{
    private readonly object gate = new();
    private readonly Dictionary<Guid, Player> bySession = new();
    private readonly Dictionary<int, Player> byEntityId = new();
    private readonly HashSet<Guid> lockedCharacters = new();
    private readonly HashSet<Guid> respawning = new();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly Action<string> log;
    private readonly Action<CharacterPersistenceSnapshot>? onImmediatePersist;
    private readonly Action<IReadOnlyList<Guid>>? onLootPublicPersist;
    private readonly Action<IReadOnlyList<Guid>>? onLootExpiredPersist;
    private readonly ConcurrentQueue<Guid> publicLootPersistQueue = new();
    private readonly ConcurrentQueue<Guid> expiredLootPersistQueue = new();
    private readonly MonsterManager monsters;
    private readonly CombatEngine combat;
    private readonly LootResolver lootResolver;
    private readonly WorldLootManager worldLoot = new();
    private readonly ServerMetrics metrics;
    private double lastStepSeconds;
    private int nextEntityId;
    private long tick;

    public WorldState(
        Action<string> log,
        Action<CharacterPersistenceSnapshot>? onImmediatePersist = null,
        MonsterManagerOptions? monsterOptions = null,
        CombatOptions? combatOptions = null,
        ServerMetrics? metrics = null,
        IPersistenceStore? rewardStore = null,
        LootOptions? lootOptions = null,
        Action<IReadOnlyList<Guid>>? onLootExpiredPersist = null,
        Action<IReadOnlyList<Guid>>? onLootPublicPersist = null)
    {
        this.log = log;
        this.rewardStore = rewardStore;
        this.onImmediatePersist = onImmediatePersist;
        this.onLootExpiredPersist = onLootExpiredPersist;
        this.onLootPublicPersist = onLootPublicPersist;
        this.metrics = metrics ?? new ServerMetrics();
        combat = new CombatEngine(combatOptions ?? new CombatOptions(), this.metrics, log);
        lootResolver = new LootResolver(lootOptions ?? new LootOptions());
        monsters = new MonsterManager(monsterOptions ?? new MonsterManagerOptions(), log);
        monsters.InitializeSpawns(tick);

        if (rewardStore != null)
        {
            var persistedLoot = rewardStore.LoadActiveWorldLoot(DateTime.UtcNow);
            worldLoot.Hydrate(persistedLoot);
            if (persistedLoot.Count > 0)
                this.log($"LOOT_HYDRATED active={persistedLoot.Count}");
        }
    }

    public int ActiveCount
    {
        get { lock (gate) return bySession.Count; }
    }

    public int ActiveMonsterCount
    {
        get { lock (gate) return monsters.ActiveCount; }
    }

    public int ActiveLootCount
    {
        get { lock (gate) return worldLoot.ActiveCount; }
    }

    public string FormatMetricsSummary()
    {
        int players;
        int monsterCount;
        int lootCount;
        lock (gate)
        {
            players = bySession.Count;
            monsterCount = monsters.ActiveCount;
            lootCount = worldLoot.ActiveCount;
        }
        return metrics.FormatSummary(players, monsterCount, lootCount);
    }

    private int AllocatePlayerEntityIdLocked()
    {
        if (nextEntityId + 1 >= MonsterProtocol.EntityIdBase)
            throw new InvalidOperationException("Player EntityId range exhausted before MonsterProtocol.EntityIdBase.");
        return ++nextEntityId;
    }

    public bool IsCharacterLocked(Guid characterId)
    {
        lock (gate) return lockedCharacters.Contains(characterId);
    }

    public (Map Map, Vector2 Position, bool Sanitized) ValidateRestoreLocation(string mapId, float x, float z)
    {
        if (RedweirCitySave.IsRedweir(mapId) && RedweirCitySave.CanEnter(mapId))
        {
            var city = Map.All[City.Name];
            var at = new Vector2(x, z);
            if (WorldProtocol.IsFinite(x) && WorldProtocol.IsFinite(z) &&
                city.SafeSpawn(at) && city.Network.Reach(at))
                return (city, at, false);
            return (city, city.Spawn, true);
        }
        if (Map.All.TryGetValue(mapId, out var map) && map.Grid == null && map.Network == null &&
            WorldProtocol.IsFinite(x) && WorldProtocol.IsFinite(z))
        {
            var point = new Vector2(x, z);
            if (map.SafeSpawn(point))
                return (map, point, false);
            if (map.Contains(point) && map.AtGate(point))
                return (map, map.Spawn, true);
        }
        var fallback = Map.All["Map_A"];
        return (fallback, fallback.Spawn, true);
    }

    // Legacy unauthenticated mode (Phase 003/004/005 regression only).
    public Player AddLegacySession(Guid sessionId, Action disconnectSlowPeer, out int activeCount, bool market = false)
    {
        List<CharacterPersistenceSnapshot>? persistAfterLock;
        Player player;
        lock (gate)
        {
            persistAfterLock = StepAllLocked();
            int entityId = AllocatePlayerEntityIdLocked();
            player = new Player(entityId, sessionId, disconnectSlowPeer, market ? Map.All[MarketGrid.Name] : null, metrics: metrics);
            if (!bySession.TryAdd(sessionId, player) || !byEntityId.TryAdd(entityId, player))
                throw new InvalidOperationException("Duplicate session or entity id.");
            tick++;
            string spawnLine = player.FormatSpawn(tick);
            foreach (var peer in bySession.Values)
            {
                if (peer.EntityId != player.EntityId && peer.SyncEnabled && peer.Map.Id == player.Map.Id)
                    peer.Enqueue(spawnLine);
            }
            player.MarkBroadcasted();
            activeCount = bySession.Count;
        }
        DispatchImmediatePersistence(persistAfterLock);
        return player;
    }

    // Phase 006/007 authenticated world entry with atomic duplicate-character login lock and immediate snapshot.
    public bool TryAddPersistentSession(
        Guid sessionId,
        Guid accountId,
        Guid characterId,
        string characterName,
        string savedMapId,
        float savedX,
        float savedZ,
        CharacterStatsSnapshot stats, long exp,
        Action disconnectSlowPeer,
        out Player? player,
        out int activeCount,
        out bool sanitized,
        CharacterInventorySnapshot? initialInventory = null)
    {
        List<CharacterPersistenceSnapshot>? persistAfterLock;
        lock (gate)
        {
            persistAfterLock = StepAllLocked();
            if (bySession.ContainsKey(sessionId) || !lockedCharacters.Add(characterId))
            {
                player = null;
                activeCount = bySession.Count;
                sanitized = false;
                return false;
            }

            var (map, pos, wasSanitized) = ValidateRestoreLocation(savedMapId, savedX, savedZ);
            sanitized = wasSanitized;
            if (wasSanitized)
                log($"SANITIZE_SPAWN char={characterId:N} raw={savedMapId}({savedX:F4},{savedZ:F4}) -> {map.Id}({pos.X:F4},{pos.Y:F4})");

            int entityId = AllocatePlayerEntityIdLocked();
            player = new Player(entityId, sessionId, disconnectSlowPeer, map, pos, characterName, accountId, characterId, stats, metrics)
            {
                SyncEnabled = true,
                PendingRewards = pendingByCharacter.GetValueOrDefault(characterId, Task.CompletedTask),
                Exp = exp
            };
            if (!bySession.TryAdd(sessionId, player) || !byEntityId.TryAdd(entityId, player))
            {
                lockedCharacters.Remove(characterId);
                throw new InvalidOperationException("Duplicate session or entity id.");
            }

            tick++;
            string spawnLine = player.FormatSpawn(tick);
            string? hpLine = player.IsDead || player.CurrentHp < player.MaxHp
                ? CombatProtocol.FormatHp(player.EntityId, 0, player.CurrentHp, player.MaxHp, player.IsDead, player.Map.Id, tick)
                : null;
            foreach (var peer in bySession.Values)
            {
                if (peer.EntityId != player.EntityId && peer.SyncEnabled && peer.Map.Id == player.Map.Id)
                {
                    peer.Enqueue(spawnLine);
                    if (hpLine != null) peer.Enqueue(hpLine);
                }
            }

            player.Enqueue(AccountProtocol.FormatWorldEntered(entityId, characterId, characterName, map.Id, pos.X, pos.Y));
            player.Enqueue(StatsProtocol.FormatStats(stats));
            if (initialInventory != null)
                SendInventorySnapshotToPlayerLocked(player, initialInventory);
            EnqueueFullSnapshotLocked(player, tick);
            player.MarkBroadcasted();
            activeCount = bySession.Count;
        }
        DispatchImmediatePersistence(persistAfterLock);
        return true;
    }

    // Removes session from live world while optionally holding characterId lock until persistence flush completes.
    public bool DetachSession(
        Guid sessionId,
        string reason,
        bool keepCharacterLocked,
        bool completeOutboundChannel,
        out int entityId,
        out CharacterPersistenceSnapshot? persistenceSnapshot,
        out int activeCount)
    {
        List<CharacterPersistenceSnapshot>? persistAfterLock;
        bool removed;
        lock (gate)
        {
            persistAfterLock = StepAllLocked();
            if (!bySession.Remove(sessionId, out var player))
            {
                entityId = 0;
                persistenceSnapshot = null;
                activeCount = bySession.Count;
                removed = false;
            }
            else
            {
                byEntityId.Remove(player.EntityId);
                monsters.NotifyPlayerUnavailable(player.EntityId);
                if (completeOutboundChannel)
                    player.Outbound.Writer.TryComplete();
                entityId = player.EntityId;
                persistenceSnapshot = player.CharacterId.HasValue
                    ? new CharacterPersistenceSnapshot(
                        player.CharacterId.Value,
                        player.Map.Id,
                        player.Position.X,
                        player.Position.Y,
                        player.CurrentHp,
                        player.CurrentSp, player.Stats?.Level ?? 1)
                    : null;
                if (player.CharacterId.HasValue && !keepCharacterLocked)
                    lockedCharacters.Remove(player.CharacterId.Value);

                tick++;
                string despawnLine = WorldProtocol.FormatDespawn(player.EntityId, player.Map.Id, reason, tick);
                foreach (var peer in bySession.Values)
                {
                    if (peer.SyncEnabled && peer.Map.Id == player.Map.Id)
                        peer.Enqueue(despawnLine);
                }
                activeCount = bySession.Count;
                removed = true;
            }
        }
        DispatchImmediatePersistence(persistAfterLock);
        return removed;
    }

    public void ReleaseCharacterLock(Guid characterId)
    {
        lock (gate)
        {
            lockedCharacters.Remove(characterId);
        }
    }

    public List<CharacterPersistenceSnapshot> CollectPersistenceStates(bool dirtyOnly)
    {
        lock (gate)
        {
            var result = new List<CharacterPersistenceSnapshot>();
            foreach (var player in bySession.Values)
            {
                if (!player.CharacterId.HasValue) continue;
                // Do not capture the old dead state while the safe-point write is in flight.
                if (respawning.Contains(player.SessionId) || (dirtyOnly && !player.NeedsPersistence)) continue;
                result.Add(new CharacterPersistenceSnapshot(
                    player.CharacterId.Value,
                    player.Map.Id,
                    player.Position.X,
                    player.Position.Y,
                    player.CurrentHp,
                    player.CurrentSp, player.Stats?.Level ?? 1));
            }
            return result;
        }
    }

    public void MarkPersisted(IReadOnlyList<CharacterPersistenceSnapshot> saved)
    {
        if (saved.Count == 0) return;
        lock (gate)
        {
            foreach (var item in saved)
            {
                foreach (var player in bySession.Values)
                {
                    if (player.CharacterId == item.CharacterId)
                    {
                        if (item.Sequence > player.LastPersistedSequence)
                        {
                            player.LastPersistedSequence = item.Sequence;
                            player.MarkPersisted(item.MapId, new Vector2(item.PosX, item.PosZ), item.CurrentHp, item.CurrentSp);
                        }
                        break;
                    }
                }
            }
        }
    }

    public bool EnableSync(Guid sessionId)
    {
        List<CharacterPersistenceSnapshot>? persistAfterLock;
        bool ok;
        lock (gate)
        {
            persistAfterLock = StepAllLocked();
            if (!bySession.TryGetValue(sessionId, out var player))
            {
                ok = false;
            }
            else
            {
                player.SyncEnabled = true;
                tick++;
                EnqueueFullSnapshotLocked(player, tick);
                player.MarkBroadcasted();
                ok = true;
            }
        }
        DispatchImmediatePersistence(persistAfterLock);
        return ok;
    }

    public bool SendSnapshot(Guid sessionId)
    {
        List<CharacterPersistenceSnapshot>? persistAfterLock;
        bool ok;
        lock (gate)
        {
            persistAfterLock = StepAllLocked();
            if (!bySession.TryGetValue(sessionId, out var player))
            {
                ok = false;
            }
            else
            {
                tick++;
                EnqueueFullSnapshotLocked(player, tick);
                player.MarkBroadcasted();
                ok = true;
            }
        }
        DispatchImmediatePersistence(persistAfterLock);
        return ok;
    }

    // Legacy Phase 004 request-response path (Base TCP v1 mode).
    public string HandleBaseStateOrMove(Guid sessionId, string request)
    {
        List<CharacterPersistenceSnapshot>? persistAfterLock;
        string response;
        lock (gate)
        {
            persistAfterLock = StepAllLocked();
            if (!bySession.TryGetValue(sessionId, out var player))
            {
                response = Protocol.InvalidMove;
            }
            else if (request == Protocol.State)
            {
                response = player.FormatPos();
            }
            else if (!player.TrySetTarget(request))
            {
                response = Protocol.InvalidMove;
            }
            else
            {
                if (player.HasBroadcastDelta())
                {
                    tick++;
                    string updateLine = player.FormatUpdate(tick);
                    foreach (var peer in bySession.Values)
                    {
                        if (peer.EntityId != player.EntityId && peer.SyncEnabled && peer.Map.Id == player.Map.Id)
                            peer.Enqueue(updateLine);
                    }
                    player.MarkBroadcasted();
                }
                response = player.FormatPos();
            }
        }
        DispatchImmediatePersistence(persistAfterLock);
        return response;
    }

    // Phase 005/006/007 multiplayer sync mode MOVE path (clicking ground cancels attack intent).
    public bool HandleSyncMove(Guid sessionId, string request)
    {
        List<CharacterPersistenceSnapshot>? persistAfterLock;
        bool ok;
        lock (gate)
        {
            persistAfterLock = StepAllLocked();
            if (!bySession.TryGetValue(sessionId, out var player))
            {
                ok = false;
            }
            else if (player.IsDead)
            {
                player.Enqueue(CombatProtocol.FormatCombatErr(CombatProtocol.ErrDead));
                ok = false;
            }
            else if (!player.TrySetTarget(request))
            {
                player.Enqueue(Protocol.InvalidMove);
                ok = false;
            }
            else
            {
                bool cancelledAttack = player.CancelAttack();
                tick++;
                if (cancelledAttack)
                {
                    BroadcastMapLineLocked(
                        player.Map.Id,
                        CombatProtocol.FormatTarget(player.EntityId, 0, 0, player.Map.Id, tick),
                        isMonster: false,
                        excludedPeerIds: null);
                }
                player.Enqueue(player.FormatSelf(tick));
                string updateLine = player.FormatUpdate(tick);
                foreach (var peer in bySession.Values)
                {
                    if (peer.EntityId != player.EntityId && peer.SyncEnabled && peer.Map.Id == player.Map.Id)
                        peer.Enqueue(updateLine);
                }
                player.MarkBroadcasted();
                ok = true;
            }
        }
        DispatchImmediatePersistence(persistAfterLock);
        return ok;
    }

    // Phase 007-C: Server-validated player melee attack intent (NEVER accepts client damage/HP).
    public bool HandleAttackIntent(Guid sessionId, string request)
    {
        List<CharacterPersistenceSnapshot>? persistAfterLock;
        bool ok = false;
        lock (gate)
        {
            persistAfterLock = StepAllLocked();
            if (!bySession.TryGetValue(sessionId, out var player))
                goto Done;

            if (!CombatProtocol.TryParseAttack(request, out int targetId, out int targetGen))
            {
                player.Enqueue(CombatProtocol.FormatCombatErr(CombatProtocol.ErrInvalid));
                goto Done;
            }

            if (player.IsDead)
            {
                player.Enqueue(CombatProtocol.FormatCombatErr(CombatProtocol.ErrDead));
                goto Done;
            }

            if (player.Map.IsSafeZone)
            {
                player.Enqueue(CombatProtocol.FormatCombatErr(CombatProtocol.ErrSafeZone));
                goto Done;
            }

            if (!WorldProtocol.IsFinite(player.Position.X) || !WorldProtocol.IsFinite(player.Position.Y))
            {
                player.Enqueue(CombatProtocol.FormatCombatErr(CombatProtocol.ErrInvalid));
                goto Done;
            }

            if (targetId == player.EntityId || byEntityId.ContainsKey(targetId))
            {
                player.Enqueue(CombatProtocol.FormatCombatErr(CombatProtocol.ErrPvpDisabled));
                goto Done;
            }

            if (!MonsterProtocol.IsMonsterEntityId(targetId))
            {
                player.Enqueue(CombatProtocol.FormatCombatErr(CombatProtocol.ErrInvalidTarget));
                goto Done;
            }

            if (!monsters.TryGetMonster(targetId, out var monster) || monster == null)
            {
                string err = targetId <= monsters.MaxAllocatedEntityId
                    ? CombatProtocol.ErrStaleTarget
                    : CombatProtocol.ErrTargetNotFound;
                player.Enqueue(CombatProtocol.FormatCombatErr(err));
                goto Done;
            }

            if (monster.IsDead)
            {
                player.Enqueue(CombatProtocol.FormatCombatErr(CombatProtocol.ErrTargetDead));
                goto Done;
            }

            if (monster.SpawnGeneration != targetGen)
            {
                player.Enqueue(CombatProtocol.FormatCombatErr(CombatProtocol.ErrStaleTarget));
                goto Done;
            }

            if (monster.Map.Id != player.Map.Id)
            {
                player.Enqueue(CombatProtocol.FormatCombatErr(CombatProtocol.ErrWrongMap));
                goto Done;
            }

            player.SetAttackTarget(monster.EntityId, monster.SpawnGeneration);
            tick++;
            long actionTick = tick;

            var combatBroadcasts = new List<CombatBroadcast>();
            var monsterEvents = new List<MonsterWorldEvent>();

            combatBroadcasts.Add(new CombatBroadcast(
                player.Map.Id,
                CombatProtocol.FormatTarget(player.EntityId, monster.EntityId, monster.SpawnGeneration, player.Map.Id, actionTick),
                isMonster: false));

            float dist = Vector2.Distance(player.Position, monster.CurrentPosition);
            if (dist <= CombatConstants.PlayerAttackRange)
            {
                if (player.Moving)
                {
                    player.StopMovement();
                    BroadcastPlayerSelfAndUpdateLocked(player, actionTick);
                }

                if (player.AttackCooldownRemaining <= 0f)
                {
                    ExecutePlayerHitLocked(player, monster, actionTick, combatBroadcasts, monsterEvents);
                }
            }
            else
            {
                Vector2 approach = ComputeSafeApproachPoint(player, monster.CurrentPosition);
                if (player.TrySetApproachTarget(approach))
                    BroadcastPlayerSelfAndUpdateLocked(player, actionTick);
            }

            for (int i = 0; i < combatBroadcasts.Count; i++)
                BroadcastMapLineLocked(combatBroadcasts[i].MapId, combatBroadcasts[i].WireLine, combatBroadcasts[i].IsMonster, null);
            for (int i = 0; i < monsterEvents.Count; i++)
                BroadcastMonsterEventLocked(monsterEvents[i], null);

            ok = true;
        }
    Done:
        DispatchImmediatePersistence(persistAfterLock);
        return ok;
    }

    public bool HandleCancelAttack(Guid sessionId)
    {
        List<CharacterPersistenceSnapshot>? persistAfterLock;
        bool cancelled = false;
        lock (gate)
        {
            persistAfterLock = StepAllLocked();
            if (bySession.TryGetValue(sessionId, out var player) && player.CancelAttack())
            {
                tick++;
                BroadcastMapLineLocked(
                    player.Map.Id,
                    CombatProtocol.FormatTarget(player.EntityId, 0, 0, player.Map.Id, tick),
                    isMonster: false,
                    excludedPeerIds: null);
                cancelled = true;
            }
        }
        DispatchImmediatePersistence(persistAfterLock);
        return cancelled;
    }

    // Atomic safe-point respawn at Map_A (0,0) with full HP/SP restore; DB commit succeeds BEFORE state transition.
    public bool TryRespawnPlayer(
        Guid sessionId,
        Func<CharacterPersistenceSnapshot, bool> persistRespawnAtomic,
        out bool storageFailed)
    {
        storageFailed = false;
        List<CharacterPersistenceSnapshot>? persistAfterLock;
        CharacterPersistenceSnapshot? plannedSnapshot = null;
        bool validRequest = false;

        lock (gate)
        {
            persistAfterLock = StepAllLocked();
            if (!bySession.TryGetValue(sessionId, out var player))
            {
                DispatchImmediatePersistence(persistAfterLock);
                return false;
            }
            if (!player.IsDead || !respawning.Add(sessionId))
            {
                player.Enqueue(CombatProtocol.FormatCombatErr(CombatProtocol.ErrNotDead));
                DispatchImmediatePersistence(persistAfterLock);
                return false;
            }
            var safeMap = Map.All[CombatConstants.RespawnMapId];
            if (player.CharacterId.HasValue)
            {
                plannedSnapshot = new CharacterPersistenceSnapshot(
                    player.CharacterId.Value,
                    safeMap.Id,
                    safeMap.Spawn.X,
                    safeMap.Spawn.Y,
                    player.MaxHp,
                    player.MaxSp, player.Stats?.Level ?? 1);
            }
            validRequest = true;
        }

        DispatchImmediatePersistence(persistAfterLock);
        if (!validRequest) return false;

        // Commit respawn atomically to SQLite BEFORE updating live world state (prevents DB/memory divergence).
        if (plannedSnapshot.HasValue && !persistRespawnAtomic(plannedSnapshot.Value))
        {
            storageFailed = true;
            lock (gate)
            {
                respawning.Remove(sessionId);
                if (bySession.TryGetValue(sessionId, out var p))
                    p.Enqueue(Protocol.StorageError);
            }
            return false;
        }

        lock (gate)
        {
            respawning.Remove(sessionId);
            if (!bySession.TryGetValue(sessionId, out var player) || !player.IsDead)
                return false;

            var oldMap = player.Map;
            var safeMap = Map.All[CombatConstants.RespawnMapId];
            player.ApplyRespawn(safeMap, safeMap.Spawn);
            if (plannedSnapshot.HasValue) player.LastPersistedSequence = plannedSnapshot.Value.Sequence;
            player.MarkPersisted(safeMap.Id, safeMap.Spawn, player.CurrentHp, player.CurrentSp);
            monsters.NotifyPlayerUnavailable(player.EntityId);

            tick++;
            long respawnTick = tick;
            long eventId = combat.AllocateEventId();

            if (oldMap.Id != safeMap.Id)
            {
                string despawnLine = WorldProtocol.FormatDespawn(player.EntityId, oldMap.Id, WorldProtocol.ReasonMap, respawnTick);
                string spawnLine = player.FormatSpawn(respawnTick);
                foreach (var peer in bySession.Values)
                {
                    if (!peer.SyncEnabled || peer.EntityId == player.EntityId) continue;
                    if (peer.Map.Id == oldMap.Id) peer.Enqueue(despawnLine);
                    else if (peer.Map.Id == safeMap.Id) peer.Enqueue(spawnLine);
                }
            }
            else
            {
                string hpLine = CombatProtocol.FormatHp(player.EntityId, 0, player.CurrentHp, player.MaxHp, false, safeMap.Id, respawnTick);
                BroadcastMapLineLocked(safeMap.Id, hpLine, isMonster: false, excludedPeerIds: null);
            }

            player.Enqueue(CombatProtocol.FormatRespawn(
                eventId,
                player.EntityId,
                safeMap.Id,
                player.Generation,
                player.Position.X,
                player.Position.Y,
                player.CurrentHp,
                player.MaxHp,
                player.CurrentSp,
                player.MaxSp,
                respawnTick));
            player.Enqueue(WorldProtocol.FormatMap(
                player.EntityId,
                safeMap.Id,
                player.Generation,
                player.Position.X,
                player.Position.Y,
                respawnTick));
            if (player.Stats != null)
                player.Enqueue(StatsProtocol.FormatStats(player.Stats));
            EnqueueFullSnapshotLocked(player, respawnTick);
            player.MarkBroadcasted();
            metrics.RecordCombatEvent();

            log($"PLAYER_RESPAWN char={player.CharacterId:N} entity={player.EntityId} map={safeMap.Id} pos=({player.Position.X:F4},{player.Position.Y:F4}) hp={player.CurrentHp}/{player.MaxHp} sp={player.CurrentSp}/{player.MaxSp}");
            return true;
        }
    }

    public string? GetPosLine(Guid sessionId)
    {
        List<CharacterPersistenceSnapshot>? persistAfterLock;
        string? pos;
        lock (gate)
        {
            persistAfterLock = StepAllLocked();
            pos = bySession.TryGetValue(sessionId, out var player) ? player.FormatPos() : null;
        }
        DispatchImmediatePersistence(persistAfterLock);
        return pos;
    }

    public void StepTick()
    {
        long startTs = Stopwatch.GetTimestamp();
        List<CharacterPersistenceSnapshot>? persistAfterLock;
        lock (gate)
        {
            persistAfterLock = StepAllLocked();
        }
        DispatchImmediatePersistence(persistAfterLock);
        double elapsedMs = (Stopwatch.GetTimestamp() - startTs) * 1000d / Stopwatch.Frequency;
        metrics.RecordTick(elapsedMs);
        if (Interlocked.Exchange(ref rewardsSinceTick, 0) > 0 || Volatile.Read(ref rewardDepth) > 0)
            log($"REWARD_TICK ms={elapsedMs:F4} depth={Volatile.Read(ref rewardDepth)}");
    }

    // Local-stdin admin/test harness lifecycle hooks (never exposed over TCP).
    public bool TryAdminDespawnMonster(int entityId, string reason = MonsterProtocol.ReasonLifecycle)
    {
        List<CharacterPersistenceSnapshot>? persistAfterLock;
        bool ok;
        lock (gate)
        {
            persistAfterLock = StepAllLocked();
            long nextTick = tick + 1;
            ok = monsters.TryDespawn(entityId, reason, nextTick, out var evt);
            if (ok && evt.HasValue)
            {
                tick = nextTick;
                ClearPlayersTargetingMonsterLocked(entityId, nextTick, null);
                BroadcastMonsterEventLocked(evt.Value, excludedPeerIds: null);
            }
        }
        DispatchImmediatePersistence(persistAfterLock);
        return ok;
    }

    public bool TryAdminDisplaceMonster(int entityId, float x, float z)
    {
        List<CharacterPersistenceSnapshot>? persistAfterLock;
        bool ok;
        lock (gate)
        {
            persistAfterLock = StepAllLocked();
            long nextTick = tick + 1;
            ok = monsters.TryDisplaceAdmin(entityId, x, z, nextTick, out var evt);
            if (ok && evt.HasValue)
            {
                tick = nextTick;
                BroadcastMonsterEventLocked(evt.Value, excludedPeerIds: null);
            }
        }
        DispatchImmediatePersistence(persistAfterLock);
        return ok;
    }

    public bool TryAdminSpawnSlot(string spawnPointId)
    {
        List<CharacterPersistenceSnapshot>? persistAfterLock;
        bool ok;
        lock (gate)
        {
            persistAfterLock = StepAllLocked();
            long nextTick = tick + 1;
            ok = monsters.TrySpawnOnSlotAdmin(spawnPointId, nextTick, out var evt);
            if (ok && evt.HasValue)
            {
                tick = nextTick;
                BroadcastMonsterEventLocked(evt.Value, excludedPeerIds: null);
            }
        }
        DispatchImmediatePersistence(persistAfterLock);
        return ok;
    }

    private void ExecutePlayerHitLocked(
        Player player,
        MonsterInstance monster,
        long currentTick,
        List<CombatBroadcast> combatBroadcasts,
        List<MonsterWorldEvent> monsterEvents)
    {
        if (!combat.TryResolveMeleeHit(player, monster, currentTick, combatBroadcasts, out int damage, out bool killedNow, out var outcome))
            return;

        if (damage > 0 && player.CharacterId is Guid id && player.AccountId is Guid account)
        {
            var hits = monster.Contributions;
            hits[id] = (account, checked(hits.GetValueOrDefault(id).Damage + damage));
        }
        player.AttackCooldownRemaining = combat.PlayerAttackIntervalSeconds;

        if (killedNow)
        {
            QueueRewardLocked(player, monster, outcome);
            ClearPlayersTargetingMonsterLocked(monster.EntityId, currentTick, combatBroadcasts);
            if (monsters.TryDespawn(monster.EntityId, MonsterProtocol.ReasonDeath, currentTick, out var despawnEvt) && despawnEvt.HasValue)
                monsterEvents.Add(despawnEvt.Value);
        }
        else
        {
            monster.OnDamagedBy(player.EntityId);
            if (monster.HasBroadcastDelta())
            {
                monsterEvents.Add(new MonsterWorldEvent(MonsterEventKind.Update, monster.Map.Id, monster.FormatUpdate(currentTick)));
                monster.MarkBroadcasted();
            }
        }
    }

    private void ClearPlayersTargetingMonsterLocked(int monsterEntityId, long currentTick, List<CombatBroadcast>? broadcasts)
    {
        foreach (var p in bySession.Values)
        {
            if (p.AttackTargetEntityId == monsterEntityId && p.CancelAttack())
            {
                string clearLine = CombatProtocol.FormatTarget(p.EntityId, 0, 0, p.Map.Id, currentTick);
                if (broadcasts != null)
                    broadcasts.Add(new CombatBroadcast(p.Map.Id, clearLine, isMonster: false));
                else
                    BroadcastMapLineLocked(p.Map.Id, clearLine, isMonster: false, excludedPeerIds: null);
            }
        }
    }

    private Vector2 ComputeSafeApproachPoint(Player player, Vector2 targetPos)
    {
        Vector2 delta = targetPos - player.Position;
        float dist = delta.Length();
        if (dist <= CombatConstants.PlayerApproachStopDistance)
            return player.Position;
        Vector2 desired = targetPos - (delta / dist) * CombatConstants.PlayerApproachStopDistance;
        if (player.Map.Contains(desired) && !player.Map.AtGate(desired))
            return desired;
        if (player.Map.Contains(targetPos) && !player.Map.AtGate(targetPos))
            return targetPos;
        return player.Position;
    }

    private void BroadcastPlayerSelfAndUpdateLocked(Player mover, long currentTick)
    {
        if (mover.SyncEnabled)
            mover.Enqueue(mover.FormatSelf(currentTick));
        string updateLine = mover.FormatUpdate(currentTick);
        foreach (var peer in bySession.Values)
        {
            if (peer.SyncEnabled && peer.EntityId != mover.EntityId && peer.Map.Id == mover.Map.Id)
                peer.Enqueue(updateLine);
        }
        mover.MarkBroadcasted();
    }

    private void BroadcastMapLineLocked(string mapId, string wireLine, bool isMonster, HashSet<int>? excludedPeerIds)
    {
        foreach (var peer in bySession.Values)
        {
            if (!peer.SyncEnabled || peer.Map.Id != mapId)
                continue;
            if (excludedPeerIds != null && excludedPeerIds.Contains(peer.EntityId))
                continue;
            peer.Enqueue(wireLine, isMonster);
        }
    }

    private void BroadcastMonsterEventLocked(MonsterWorldEvent evt, HashSet<int>? excludedPeerIds) =>
        BroadcastMapLineLocked(evt.MapId, evt.WireLine, isMonster: true, excludedPeerIds);

    private void DispatchImmediatePersistence(List<CharacterPersistenceSnapshot>? items)
    {
        if (items != null && onImmediatePersist != null)
        {
            foreach (var item in items)
                onImmediatePersist(item);
        }

        if (onLootPublicPersist != null && !publicLootPersistQueue.IsEmpty)
        {
            var publicBatch = new List<Guid>();
            while (publicLootPersistQueue.TryDequeue(out Guid lid))
                publicBatch.Add(lid);
            if (publicBatch.Count > 0)
                onLootPublicPersist(publicBatch);
        }

        if (onLootExpiredPersist != null && !expiredLootPersistQueue.IsEmpty)
        {
            var expiredBatch = new List<Guid>();
            while (expiredLootPersistQueue.TryDequeue(out Guid lid))
                expiredBatch.Add(lid);
            if (expiredBatch.Count > 0)
                onLootExpiredPersist(expiredBatch);
        }
    }

    private List<CharacterPersistenceSnapshot>? StepAllLocked()
    {
        double now = clock.Elapsed.TotalSeconds;
        double delta = now - lastStepSeconds;
        lastStepSeconds = now;
        if (delta <= 0d) return null;

        float elapsed = (float)delta;
        List<(Player Player, Map OldMap)>? transfers = null;
        List<Player>? changed = null;
        List<CharacterPersistenceSnapshot>? persistImmediate = null;
        List<CombatBroadcast>? combatBroadcasts = null;
        List<MonsterWorldEvent>? combatMonsterEvents = null;

        bool tickAllocated = false;
        long EnsureTick()
        {
            if (!tickAllocated)
            {
                tick++;
                tickAllocated = true;
            }
            return tick;
        }

        // Phase 1A: Advance authoritative movement, cooldowns & map transfers for every player.
        foreach (var player in bySession.Values)
        {
            player.Advance(elapsed, out var oldMap);
            if (oldMap != null)
            {
                transfers ??= new List<(Player, Map)>();
                transfers.Add((player, oldMap));
                monsters.NotifyPlayerUnavailable(player.EntityId);
                log($"TRANSFER {player.SessionId:N} {player.Generation} {player.Map.Id}");
                if (player.CharacterId.HasValue)
                {
                    persistImmediate ??= new List<CharacterPersistenceSnapshot>();
                    persistImmediate.Add(new CharacterPersistenceSnapshot(
                        player.CharacterId.Value,
                        player.Map.Id,
                        player.Position.X,
                        player.Position.Y,
                        player.CurrentHp,
                        player.CurrentSp, player.Stats?.Level ?? 1));
                }
            }
            else if (player.HasBroadcastDelta())
            {
                changed ??= new List<Player>();
                changed.Add(player);
            }
        }

        // Phase 1B: Advance player melee auto-attack intents & approach steering.
        foreach (var player in bySession.Values)
        {
            if (!player.AttackTargetEntityId.HasValue) continue;
            if (player.IsDead || player.Map.IsSafeZone)
            {
                player.CancelAttack();
                long t = EnsureTick();
                combatBroadcasts ??= new List<CombatBroadcast>();
                combatBroadcasts.Add(new CombatBroadcast(
                    player.Map.Id,
                    CombatProtocol.FormatTarget(player.EntityId, 0, 0, player.Map.Id, t),
                    isMonster: false));
                continue;
            }

            int targetId = player.AttackTargetEntityId.Value;
            if (!monsters.TryGetMonster(targetId, out var monster) ||
                monster == null ||
                monster.IsDead ||
                monster.SpawnGeneration != player.AttackTargetGeneration ||
                monster.Map.Id != player.Map.Id)
            {
                player.CancelAttack();
                long t = EnsureTick();
                combatBroadcasts ??= new List<CombatBroadcast>();
                combatBroadcasts.Add(new CombatBroadcast(
                    player.Map.Id,
                    CombatProtocol.FormatTarget(player.EntityId, 0, 0, player.Map.Id, t),
                    isMonster: false));
                continue;
            }

            float dist = Vector2.Distance(player.Position, monster.CurrentPosition);
            if (dist <= CombatConstants.PlayerAttackRange)
            {
                if (player.Moving)
                {
                    player.StopMovement();
                    if (changed == null || !changed.Contains(player))
                    {
                        changed ??= new List<Player>();
                        changed.Add(player);
                    }
                }
                if (player.AttackCooldownRemaining <= 0f)
                {
                    long t = EnsureTick();
                    combatBroadcasts ??= new List<CombatBroadcast>();
                    combatMonsterEvents ??= new List<MonsterWorldEvent>();
                    ExecutePlayerHitLocked(player, monster, t, combatBroadcasts, combatMonsterEvents);
                }
            }
            else
            {
                Vector2 desired = ComputeSafeApproachPoint(player, monster.CurrentPosition);
                if (Vector2.Distance(player.Target, desired) > 0.25f && player.TrySetApproachTarget(desired))
                {
                    if (changed == null || !changed.Contains(player))
                    {
                        changed ??= new List<Player>();
                        changed.Add(player);
                    }
                }
            }
        }

        if (transfers != null || changed != null)
            EnsureTick();

        // Phase 1C: Advance authoritative server-side monster spawns, timers, FSM AI & retaliation attacks.
        (bool Valid, Vector2 Position) ResolveTargetPlayer(int playerEntityId, string requiredMapId)
        {
            if (byEntityId.TryGetValue(playerEntityId, out var target) &&
                target.IsAlive &&
                target.Map.Id == requiredMapId &&
                !target.Map.IsSafeZone)
            {
                return (true, target.Position);
            }
            return (false, Vector2.Zero);
        }

        void OnMonsterAttackReady(MonsterInstance attacker, int targetPlayerId)
        {
            if (!byEntityId.TryGetValue(targetPlayerId, out var targetPlayer) ||
                !targetPlayer.IsAlive ||
                targetPlayer.Map.Id != attacker.Map.Id ||
                targetPlayer.Map.IsSafeZone)
                return;

            long t = EnsureTick();
            combatBroadcasts ??= new List<CombatBroadcast>();
            if (!combat.TryResolveMeleeHit(attacker, targetPlayer, t, combatBroadcasts, out _, out bool playerKilled, out _))
                return;

            attacker.AttackCooldownRemaining = combat.MonsterAttackIntervalSeconds;
            if (targetPlayer.SyncEnabled && targetPlayer.Stats != null)
                targetPlayer.Enqueue(StatsProtocol.FormatStats(targetPlayer.Stats));

            if (playerKilled)
            {
                monsters.NotifyPlayerUnavailable(targetPlayer.EntityId);
                combatBroadcasts.Add(new CombatBroadcast(
                    targetPlayer.Map.Id,
                    CombatProtocol.FormatTarget(targetPlayer.EntityId, 0, 0, targetPlayer.Map.Id, t),
                    isMonster: false));
                if (changed == null || !changed.Contains(targetPlayer))
                {
                    changed ??= new List<Player>();
                    changed.Add(targetPlayer);
                }
                if (targetPlayer.CharacterId.HasValue)
                {
                    persistImmediate ??= new List<CharacterPersistenceSnapshot>();
                    persistImmediate.Add(new CharacterPersistenceSnapshot(
                        targetPlayer.CharacterId.Value,
                        targetPlayer.Map.Id,
                        targetPlayer.Position.X,
                        targetPlayer.Position.Y,
                        targetPlayer.CurrentHp,
                        targetPlayer.CurrentSp, targetPlayer.Stats?.Level ?? 1));
                }
                log($"PLAYER_DEAD char={targetPlayer.CharacterId:N} entity={targetPlayer.EntityId} killer={attacker.EntityId} map={targetPlayer.Map.Id}");
            }
        }

        var monsterEvents = monsters.Step(elapsed, EnsureTick, ResolveTargetPlayer, OnMonsterAttackReady);

        // Phase 1D: Advance 30s owner-protection -> 31-45s public unlock & 45s expiration (DB flushed off-lock).
        DateTime lootNowUtc = DateTime.UtcNow;
        worldLoot.StepLifecycle(lootNowUtc, out var becamePublic, out var expiredLoots);
        if (becamePublic != null)
        {
            for (int i = 0; i < becamePublic.Count; i++)
            {
                var inst = becamePublic[i];
                publicLootPersistQueue.Enqueue(inst.Record.LootId);
                BroadcastMapLineLocked(inst.Record.MapId, worldLoot.FormatPublicLine(inst, lootNowUtc), isMonster: false, excludedPeerIds: null);
                log($"LOOT_PUBLIC id={inst.Record.LootId:N} owner={inst.Record.OwnerCharacterId:N} item={inst.Record.ItemDefinitionId} qty={inst.Record.Quantity} map={inst.Record.MapId} remMs={inst.RemainingMs(lootNowUtc)}");
            }
        }
        if (expiredLoots != null)
        {
            for (int i = 0; i < expiredLoots.Count; i++)
            {
                var inst = expiredLoots[i];
                expiredLootPersistQueue.Enqueue(inst.Record.LootId);
                BroadcastMapLineLocked(inst.Record.MapId, worldLoot.FormatDespawnLine(inst), isMonster: false, excludedPeerIds: null);
                log($"LOOT_EXPIRED id={inst.Record.LootId:N} owner={inst.Record.OwnerCharacterId:N} public={inst.IsPublicUnlocked} item={inst.Record.ItemDefinitionId} qty={inst.Record.Quantity} map={inst.Record.MapId}");
            }
        }

        if (transfers == null && changed == null && monsterEvents == null && combatBroadcasts == null && combatMonsterEvents == null)
            return null;

        HashSet<int>? transferredIds = null;
        if (transfers != null)
        {
            transferredIds = new HashSet<int>();
            foreach (var item in transfers) transferredIds.Add(item.Player.EntityId);

            // Phase 2A: Emit map-isolated despawns, spawns, and destination snapshots (including map monsters).
            foreach (var (mover, oldMap) in transfers)
            {
                string despawnLine = WorldProtocol.FormatDespawn(mover.EntityId, oldMap.Id, WorldProtocol.ReasonMap, tick);
                string spawnLine = mover.FormatSpawn(tick);
                string? hpLine = mover.IsDead || mover.CurrentHp < mover.MaxHp
                    ? CombatProtocol.FormatHp(mover.EntityId, 0, mover.CurrentHp, mover.MaxHp, mover.IsDead, mover.Map.Id, tick)
                    : null;

                foreach (var peer in bySession.Values)
                {
                    if (!peer.SyncEnabled || peer.EntityId == mover.EntityId) continue;
                    if (peer.Map.Id == oldMap.Id)
                    {
                        peer.Enqueue(despawnLine);
                    }
                    else if (peer.Map.Id == mover.Map.Id && !transferredIds.Contains(peer.EntityId))
                    {
                        peer.Enqueue(spawnLine);
                        if (hpLine != null) peer.Enqueue(hpLine);
                    }
                }

                if (mover.SyncEnabled)
                {
                    mover.Enqueue(WorldProtocol.FormatMap(
                        mover.EntityId, mover.Map.Id, mover.Generation, mover.Position.X, mover.Position.Y, tick));
                    EnqueueFullSnapshotLocked(mover, tick);
                }
                mover.MarkBroadcasted();
            }
        }

        // Phase 2B: Emit player movement deltas to self and same-map peers.
        if (changed != null)
        {
            foreach (var mover in changed)
            {
                if (mover.SyncEnabled)
                    mover.Enqueue(mover.FormatSelf(tick));

                string updateLine = mover.FormatUpdate(tick);
                foreach (var peer in bySession.Values)
                {
                    if (!peer.SyncEnabled || peer.EntityId == mover.EntityId || peer.Map.Id != mover.Map.Id)
                        continue;
                    if (transferredIds != null && transferredIds.Contains(peer.EntityId))
                        continue;
                    peer.Enqueue(updateLine);
                }
                mover.MarkBroadcasted();
            }
        }

        // Phase 2C: Emit combat broadcasts & map-isolated monster updates.
        if (combatBroadcasts != null)
        {
            for (int i = 0; i < combatBroadcasts.Count; i++)
                BroadcastMapLineLocked(combatBroadcasts[i].MapId, combatBroadcasts[i].WireLine, combatBroadcasts[i].IsMonster, transferredIds);
        }
        if (combatMonsterEvents != null)
        {
            for (int i = 0; i < combatMonsterEvents.Count; i++)
                BroadcastMonsterEventLocked(combatMonsterEvents[i], transferredIds);
        }
        if (monsterEvents != null)
        {
            for (int i = 0; i < monsterEvents.Count; i++)
                BroadcastMonsterEventLocked(monsterEvents[i], transferredIds);
        }

        return persistImmediate;
    }

    private void EnqueueFullSnapshotLocked(Player target, long snapshotTick)
    {
        target.Enqueue(target.FormatSelf(snapshotTick));
        if (target.IsDead || target.CurrentHp < target.MaxHp)
            target.Enqueue(CombatProtocol.FormatHp(target.EntityId, 0, target.CurrentHp, target.MaxHp, target.IsDead, target.Map.Id, snapshotTick));

        var peers = new List<Player>();
        foreach (var other in bySession.Values)
        {
            if (other.EntityId != target.EntityId && other.Map.Id == target.Map.Id)
                peers.Add(other);
        }
        var mapMonsters = monsters.GetMonstersOnMap(target.Map.Id);
        target.Enqueue(WorldProtocol.FormatSnapBegin(snapshotTick, target.Map.Id, target.Generation, peers.Count));
        foreach (var peer in peers)
        {
            target.Enqueue(peer.FormatSpawn(snapshotTick));
            if (peer.IsDead || peer.CurrentHp < peer.MaxHp)
                target.Enqueue(CombatProtocol.FormatHp(peer.EntityId, 0, peer.CurrentHp, peer.MaxHp, peer.IsDead, peer.Map.Id, snapshotTick));
        }
        for (int i = 0; i < mapMonsters.Count; i++)
            target.Enqueue(mapMonsters[i].FormatSpawn(snapshotTick), isMonster: true);
        DateTime nowUtc = DateTime.UtcNow;
        var mapLoot = worldLoot.GetVisibleOnMap(target.Map.Id, nowUtc);
        for (int i = 0; i < mapLoot.Count; i++)
            target.Enqueue(worldLoot.FormatSpawnLine(mapLoot[i], nowUtc));
        target.Enqueue(WorldProtocol.FormatSnapEnd(snapshotTick, target.Map.Id, target.Generation));
    }
}
