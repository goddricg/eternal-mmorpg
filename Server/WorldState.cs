using System.Diagnostics;
using Eternal.Shared;

// Server-authoritative world state owning all sessions, entities, map memberships, and tick updates.
internal sealed class WorldState
{
    private readonly object gate = new();
    private readonly Dictionary<Guid, Player> bySession = new();
    private readonly Dictionary<int, Player> byEntityId = new();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly Action<string> log;
    private double lastStepSeconds;
    private int nextEntityId;
    private long tick;

    public WorldState(Action<string> log)
    {
        this.log = log;
    }

    public int ActiveCount
    {
        get { lock (gate) return bySession.Count; }
    }

    public Player AddSession(Guid sessionId, Action disconnectSlowPeer, out int activeCount)
    {
        lock (gate)
        {
            StepAllLocked();
            int entityId = ++nextEntityId;
            var player = new Player(entityId, sessionId, disconnectSlowPeer);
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
            return player;
        }
    }

    public bool RemoveSession(Guid sessionId, string reason, out int entityId, out string mapId, out int activeCount)
    {
        lock (gate)
        {
            StepAllLocked();
            if (!bySession.Remove(sessionId, out var player))
            {
                entityId = 0;
                mapId = string.Empty;
                activeCount = bySession.Count;
                return false;
            }
            byEntityId.Remove(player.EntityId);
            player.Outbound.Writer.TryComplete();
            entityId = player.EntityId;
            mapId = player.Map.Id;
            tick++;
            string despawnLine = WorldProtocol.FormatDespawn(player.EntityId, player.Map.Id, reason, tick);
            foreach (var peer in bySession.Values)
            {
                if (peer.SyncEnabled && peer.Map.Id == player.Map.Id)
                    peer.Enqueue(despawnLine);
            }
            activeCount = bySession.Count;
            return true;
        }
    }

    public bool EnableSync(Guid sessionId)
    {
        lock (gate)
        {
            StepAllLocked();
            if (!bySession.TryGetValue(sessionId, out var player)) return false;
            player.SyncEnabled = true;
            tick++;
            EnqueueFullSnapshotLocked(player, tick);
            player.MarkBroadcasted();
            return true;
        }
    }

    public bool SendSnapshot(Guid sessionId)
    {
        lock (gate)
        {
            StepAllLocked();
            if (!bySession.TryGetValue(sessionId, out var player)) return false;
            tick++;
            EnqueueFullSnapshotLocked(player, tick);
            player.MarkBroadcasted();
            return true;
        }
    }

    // Legacy Phase 004 request-response path (Base TCP v1 mode).
    public string HandleBaseStateOrMove(Guid sessionId, string request)
    {
        lock (gate)
        {
            StepAllLocked();
            if (!bySession.TryGetValue(sessionId, out var player))
                return Protocol.InvalidMove;
            if (request == Protocol.State)
                return player.FormatPos();
            if (!player.TrySetTarget(request))
                return Protocol.InvalidMove;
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
            return player.FormatPos();
        }
    }

    // Phase 005 multiplayer sync mode MOVE path.
    public bool HandleSyncMove(Guid sessionId, string request)
    {
        lock (gate)
        {
            StepAllLocked();
            if (!bySession.TryGetValue(sessionId, out var player)) return false;
            if (!player.TrySetTarget(request))
            {
                player.Enqueue(Protocol.InvalidMove);
                return false;
            }
            tick++;
            player.Enqueue(player.FormatSelf(tick));
            string updateLine = player.FormatUpdate(tick);
            foreach (var peer in bySession.Values)
            {
                if (peer.EntityId != player.EntityId && peer.SyncEnabled && peer.Map.Id == player.Map.Id)
                    peer.Enqueue(updateLine);
            }
            player.MarkBroadcasted();
            return true;
        }
    }

    public string? GetPosLine(Guid sessionId)
    {
        lock (gate)
        {
            StepAllLocked();
            return bySession.TryGetValue(sessionId, out var player) ? player.FormatPos() : null;
        }
    }

    public void StepTick()
    {
        lock (gate)
        {
            StepAllLocked();
        }
    }

    private void StepAllLocked()
    {
        double now = clock.Elapsed.TotalSeconds;
        double delta = now - lastStepSeconds;
        lastStepSeconds = now;
        if (delta <= 0d || bySession.Count == 0) return;

        float elapsed = (float)delta;
        List<(Player Player, Map OldMap)>? transfers = null;
        List<Player>? changed = null;

        // Phase 1: Advance authoritative movement & map transfers for every player.
        foreach (var player in bySession.Values)
        {
            player.Advance(elapsed, out var oldMap);
            if (oldMap != null)
            {
                transfers ??= new List<(Player, Map)>();
                transfers.Add((player, oldMap));
                log($"TRANSFER {player.SessionId:N} {player.Generation} {player.Map.Id}");
            }
            else if (player.HasBroadcastDelta())
            {
                changed ??= new List<Player>();
                changed.Add(player);
            }
        }

        if (transfers == null && changed == null) return;
        tick++;

        HashSet<int>? transferredIds = null;
        if (transfers != null)
        {
            transferredIds = new HashSet<int>();
            foreach (var item in transfers) transferredIds.Add(item.Player.EntityId);

            // Phase 2A: Emit map-isolated despawns, spawns, and destination snapshots.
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
                        // Peers that also transferred into mover.Map this tick receive mover inside their destination snapshot.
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

        // Phase 2B: Emit movement deltas to self and same-map peers.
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
        target.Enqueue(WorldProtocol.FormatSnapBegin(snapshotTick, target.Map.Id, target.Generation, peers.Count));
        foreach (var peer in peers)
            target.Enqueue(peer.FormatSpawn(snapshotTick));
        target.Enqueue(WorldProtocol.FormatSnapEnd(snapshotTick, target.Map.Id, target.Generation));
    }
}
