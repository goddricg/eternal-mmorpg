using System.Diagnostics;
using System.Numerics;
using Eternal.Server;
using Eternal.Server.Monsters;
using Eternal.Shared;

// Server-authoritative world state owning all in-world entities, map memberships, active character locks, and tick updates.
internal sealed class WorldState
{
    private readonly object gate = new();
    private readonly Dictionary<Guid, Player> bySession = new();
    private readonly Dictionary<int, Player> byEntityId = new();
    private readonly HashSet<Guid> lockedCharacters = new();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly Action<string> log;
    private readonly Action<Guid, string, float, float>? onTransferPersist;
    private readonly MonsterManager monsters;
    private readonly ServerMetrics metrics;
    private double lastStepSeconds;
    private int nextEntityId;
    private long tick;

    public WorldState(
        Action<string> log,
        Action<Guid, string, float, float>? onTransferPersist = null,
        MonsterManagerOptions? monsterOptions = null,
        ServerMetrics? metrics = null)
    {
        this.log = log;
        this.onTransferPersist = onTransferPersist;
        this.metrics = metrics ?? new ServerMetrics();
        monsters = new MonsterManager(monsterOptions ?? new MonsterManagerOptions(), log);
        monsters.InitializeSpawns(tick);
    }

    public int ActiveCount
    {
        get { lock (gate) return bySession.Count; }
    }

    public int ActiveMonsterCount
    {
        get { lock (gate) return monsters.ActiveCount; }
    }

    public string FormatMetricsSummary()
    {
        int players;
        int monsterCount;
        lock (gate)
        {
            players = bySession.Count;
            monsterCount = monsters.ActiveCount;
        }
        return metrics.FormatSummary(players, monsterCount);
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
        if (Map.All.TryGetValue(mapId, out var map) &&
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
    public Player AddLegacySession(Guid sessionId, Action disconnectSlowPeer, out int activeCount)
    {
        List<(Guid CharacterId, string MapId, float PosX, float PosZ)>? persistAfterLock;
        Player player;
        lock (gate)
        {
            persistAfterLock = StepAllLocked();
            int entityId = AllocatePlayerEntityIdLocked();
            player = new Player(entityId, sessionId, disconnectSlowPeer, metrics: metrics);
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
        DispatchTransferPersistence(persistAfterLock);
        return player;
    }

    // Phase 006 authenticated world entry with atomic duplicate-character login lock and immediate snapshot.
    public bool TryAddPersistentSession(
        Guid sessionId,
        Guid accountId,
        Guid characterId,
        string characterName,
        string savedMapId,
        float savedX,
        float savedZ,
        CharacterStatsSnapshot stats,
        Action disconnectSlowPeer,
        out Player? player,
        out int activeCount,
        out bool sanitized)
    {
        List<(Guid CharacterId, string MapId, float PosX, float PosZ)>? persistAfterLock;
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
                SyncEnabled = true
            };
            if (!bySession.TryAdd(sessionId, player) || !byEntityId.TryAdd(entityId, player))
            {
                lockedCharacters.Remove(characterId);
                throw new InvalidOperationException("Duplicate session or entity id.");
            }

            tick++;
            string spawnLine = player.FormatSpawn(tick);
            foreach (var peer in bySession.Values)
            {
                if (peer.EntityId != player.EntityId && peer.SyncEnabled && peer.Map.Id == player.Map.Id)
                    peer.Enqueue(spawnLine);
            }

            player.Enqueue(AccountProtocol.FormatWorldEntered(entityId, characterId, characterName, map.Id, pos.X, pos.Y));
            player.Enqueue(StatsProtocol.FormatStats(stats));
            EnqueueFullSnapshotLocked(player, tick);
            player.MarkBroadcasted();
            activeCount = bySession.Count;
        }
        DispatchTransferPersistence(persistAfterLock);
        return true;
    }

    // Removes session from live world while optionally holding characterId lock until persistence flush completes.
    public bool DetachSession(
        Guid sessionId,
        string reason,
        bool keepCharacterLocked,
        bool completeOutboundChannel,
        out int entityId,
        out Guid? characterId,
        out string mapId,
        out Vector2 finalPosition,
        out int activeCount)
    {
        List<(Guid CharacterId, string MapId, float PosX, float PosZ)>? persistAfterLock;
        bool removed;
        lock (gate)
        {
            persistAfterLock = StepAllLocked();
            if (!bySession.Remove(sessionId, out var player))
            {
                entityId = 0;
                characterId = null;
                mapId = string.Empty;
                finalPosition = Vector2.Zero;
                activeCount = bySession.Count;
                removed = false;
            }
            else
            {
                byEntityId.Remove(player.EntityId);
                if (completeOutboundChannel)
                    player.Outbound.Writer.TryComplete();
                entityId = player.EntityId;
                characterId = player.CharacterId;
                mapId = player.Map.Id;
                finalPosition = player.Position;
                if (characterId.HasValue && !keepCharacterLocked)
                    lockedCharacters.Remove(characterId.Value);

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
        DispatchTransferPersistence(persistAfterLock);
        return removed;
    }

    public void ReleaseCharacterLock(Guid characterId)
    {
        lock (gate)
        {
            lockedCharacters.Remove(characterId);
        }
    }

    public List<(Guid CharacterId, string MapId, float PosX, float PosZ)> CollectPersistenceStates(bool dirtyOnly)
    {
        lock (gate)
        {
            var result = new List<(Guid, string, float, float)>();
            foreach (var player in bySession.Values)
            {
                if (!player.CharacterId.HasValue) continue;
                if (dirtyOnly && !player.NeedsPersistence) continue;
                result.Add((player.CharacterId.Value, player.Map.Id, player.Position.X, player.Position.Y));
            }
            return result;
        }
    }

    public void MarkPersisted(IReadOnlyList<(Guid CharacterId, string MapId, float PosX, float PosZ)> saved)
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
                        player.MarkPersisted(item.MapId, new Vector2(item.PosX, item.PosZ));
                        break;
                    }
                }
            }
        }
    }

    public bool EnableSync(Guid sessionId)
    {
        List<(Guid CharacterId, string MapId, float PosX, float PosZ)>? persistAfterLock;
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
        DispatchTransferPersistence(persistAfterLock);
        return ok;
    }

    public bool SendSnapshot(Guid sessionId)
    {
        List<(Guid CharacterId, string MapId, float PosX, float PosZ)>? persistAfterLock;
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
        DispatchTransferPersistence(persistAfterLock);
        return ok;
    }

    // Legacy Phase 004 request-response path (Base TCP v1 mode).
    public string HandleBaseStateOrMove(Guid sessionId, string request)
    {
        List<(Guid CharacterId, string MapId, float PosX, float PosZ)>? persistAfterLock;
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
        DispatchTransferPersistence(persistAfterLock);
        return response;
    }

    // Phase 005/006 multiplayer sync mode MOVE path.
    public bool HandleSyncMove(Guid sessionId, string request)
    {
        List<(Guid CharacterId, string MapId, float PosX, float PosZ)>? persistAfterLock;
        bool ok;
        lock (gate)
        {
            persistAfterLock = StepAllLocked();
            if (!bySession.TryGetValue(sessionId, out var player))
            {
                ok = false;
            }
            else if (!player.TrySetTarget(request))
            {
                player.Enqueue(Protocol.InvalidMove);
                ok = false;
            }
            else
            {
                tick++;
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
        DispatchTransferPersistence(persistAfterLock);
        return ok;
    }

    public string? GetPosLine(Guid sessionId)
    {
        List<(Guid CharacterId, string MapId, float PosX, float PosZ)>? persistAfterLock;
        string? pos;
        lock (gate)
        {
            persistAfterLock = StepAllLocked();
            pos = bySession.TryGetValue(sessionId, out var player) ? player.FormatPos() : null;
        }
        DispatchTransferPersistence(persistAfterLock);
        return pos;
    }

    public void StepTick()
    {
        long startTs = Stopwatch.GetTimestamp();
        List<(Guid CharacterId, string MapId, float PosX, float PosZ)>? persistAfterLock;
        lock (gate)
        {
            persistAfterLock = StepAllLocked();
        }
        DispatchTransferPersistence(persistAfterLock);
        double elapsedMs = (Stopwatch.GetTimestamp() - startTs) * 1000d / Stopwatch.Frequency;
        metrics.RecordTick(elapsedMs);
    }

    // Local-stdin admin/test harness lifecycle hooks (never exposed over TCP).
    public bool TryAdminDespawnMonster(int entityId, string reason = MonsterProtocol.ReasonLifecycle)
    {
        List<(Guid CharacterId, string MapId, float PosX, float PosZ)>? persistAfterLock;
        bool ok;
        lock (gate)
        {
            persistAfterLock = StepAllLocked();
            long nextTick = tick + 1;
            ok = monsters.TryDespawn(entityId, reason, nextTick, out var evt);
            if (ok && evt.HasValue)
            {
                tick = nextTick;
                BroadcastMonsterEventLocked(evt.Value, excludedPeerIds: null);
            }
        }
        DispatchTransferPersistence(persistAfterLock);
        return ok;
    }

    public bool TryAdminDisplaceMonster(int entityId, float x, float z)
    {
        List<(Guid CharacterId, string MapId, float PosX, float PosZ)>? persistAfterLock;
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
        DispatchTransferPersistence(persistAfterLock);
        return ok;
    }

    public bool TryAdminSpawnSlot(string spawnPointId)
    {
        List<(Guid CharacterId, string MapId, float PosX, float PosZ)>? persistAfterLock;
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
        DispatchTransferPersistence(persistAfterLock);
        return ok;
    }

    private void BroadcastMonsterEventLocked(MonsterWorldEvent evt, HashSet<int>? excludedPeerIds)
    {
        foreach (var peer in bySession.Values)
        {
            if (!peer.SyncEnabled || peer.Map.Id != evt.MapId)
                continue;
            if (excludedPeerIds != null && excludedPeerIds.Contains(peer.EntityId))
                continue;
            peer.Enqueue(evt.WireLine, isMonster: true);
        }
    }

    private void DispatchTransferPersistence(List<(Guid CharacterId, string MapId, float PosX, float PosZ)>? transfers)
    {
        if (transfers == null || onTransferPersist == null) return;
        foreach (var item in transfers)
            onTransferPersist(item.CharacterId, item.MapId, item.PosX, item.PosZ);
    }

    private List<(Guid CharacterId, string MapId, float PosX, float PosZ)>? StepAllLocked()
    {
        double now = clock.Elapsed.TotalSeconds;
        double delta = now - lastStepSeconds;
        lastStepSeconds = now;
        if (delta <= 0d) return null;

        float elapsed = (float)delta;
        List<(Player Player, Map OldMap)>? transfers = null;
        List<Player>? changed = null;
        List<(Guid, string, float, float)>? persistTransfers = null;

        // Phase 1A: Advance authoritative movement & map transfers for every player.
        foreach (var player in bySession.Values)
        {
            player.Advance(elapsed, out var oldMap);
            if (oldMap != null)
            {
                transfers ??= new List<(Player, Map)>();
                transfers.Add((player, oldMap));
                log($"TRANSFER {player.SessionId:N} {player.Generation} {player.Map.Id}");
                if (player.CharacterId.HasValue)
                {
                    persistTransfers ??= new List<(Guid, string, float, float)>();
                    persistTransfers.Add((player.CharacterId.Value, player.Map.Id, player.Position.X, player.Position.Y));
                }
            }
            else if (player.HasBroadcastDelta())
            {
                changed ??= new List<Player>();
                changed.Add(player);
            }
        }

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

        if (transfers != null || changed != null)
            EnsureTick();

        // Phase 1B: Advance authoritative server-side monster spawns, timers & FSM AI.
        var monsterEvents = monsters.Step(elapsed, EnsureTick);

        if (transfers == null && changed == null && monsterEvents == null) return null;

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

        // Phase 2C: Emit map-isolated monster lifecycle & AI updates to non-transferred same-map peers.
        if (monsterEvents != null)
        {
            for (int i = 0; i < monsterEvents.Count; i++)
                BroadcastMonsterEventLocked(monsterEvents[i], transferredIds);
        }

        return persistTransfers;
    }

    private void EnqueueFullSnapshotLocked(Player target, long snapshotTick)
    {
        target.Enqueue(target.FormatSelf(snapshotTick));
        var peers = new List<Player>();
        foreach (var other in bySession.Values)
        {
            if (other.EntityId != target.EntityId && other.Map.Id == target.Map.Id)
                peers.Add(other);
        }
        var mapMonsters = monsters.GetMonstersOnMap(target.Map.Id);
        target.Enqueue(WorldProtocol.FormatSnapBegin(snapshotTick, target.Map.Id, target.Generation, peers.Count));
        foreach (var peer in peers)
            target.Enqueue(peer.FormatSpawn(snapshotTick));
        for (int i = 0; i < mapMonsters.Count; i++)
            target.Enqueue(mapMonsters[i].FormatSpawn(snapshotTick), isMonster: true);
        target.Enqueue(WorldProtocol.FormatSnapEnd(snapshotTick, target.Map.Id, target.Generation));
    }
}
