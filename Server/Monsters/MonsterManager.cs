using System.Numerics;
using Eternal.Shared;

namespace Eternal.Server.Monsters;

internal sealed class MonsterManagerOptions
{
    public int Seed { get; init; } = 202607;
    public float IdleMinSeconds { get; init; } = 1.5f;
    public float IdleMaxSeconds { get; init; } = 3.5f;
    public float? RespawnDelayOverrideSeconds { get; init; }
    public int MaxAiUpdatesPerTick { get; init; } = 64;
}

internal enum MonsterEventKind
{
    Spawn,
    Update,
    Despawn
}

internal readonly struct MonsterWorldEvent
{
    public MonsterEventKind Kind { get; }
    public string MapId { get; }
    public string WireLine { get; }

    public MonsterWorldEvent(MonsterEventKind kind, string mapId, string wireLine)
    {
        Kind = kind;
        MapId = mapId;
        WireLine = wireLine;
    }
}

// Server-authoritative monster spawn, lifecycle, and bounded 20 Hz FSM AI manager.
// Always accessed strictly under WorldState lock.
internal sealed class MonsterManager
{
    private sealed class SpawnSlot
    {
        public MonsterSpawnConfig Config { get; }
        public MonsterDefinition Definition { get; }
        public Map Map { get; }
        public int ActiveCount { get; set; }
        public int NextGeneration { get; set; }
        public List<float> PendingRespawnTimers { get; } = new();

        public SpawnSlot(MonsterSpawnConfig config, MonsterDefinition definition, Map map)
        {
            Config = config;
            Definition = definition;
            Map = map;
        }
    }

    private readonly MonsterManagerOptions options;
    private readonly Action<string> log;
    private readonly Random rng;
    private readonly Dictionary<int, MonsterInstance> byEntityId = new();
    private readonly List<MonsterInstance> activeMonsters = new();
    private readonly Dictionary<string, SpawnSlot> slots = new(StringComparer.Ordinal);
    private readonly List<SpawnSlot> slotList = new();
    private int nextMonsterEntityId = MonsterProtocol.EntityIdBase;
    private int aiCursor;

    public MonsterManager(MonsterManagerOptions options, Action<string> log)
    {
        this.options = options;
        this.log = log;
        rng = new Random(options.Seed);

        MonsterCatalog.ValidateAll();
        MonsterSpawnCatalog.ValidateAll();

        foreach (var cfg in MonsterSpawnCatalog.All)
        {
            var def = MonsterCatalog.All[cfg.MonsterDefinitionId];
            var map = Map.All[cfg.MapId];
            var slot = new SpawnSlot(cfg, def, map);
            slots.Add(cfg.SpawnPointId, slot);
            slotList.Add(slot);
        }
    }

    public int ActiveCount => activeMonsters.Count;
    public int MaxAllocatedEntityId => nextMonsterEntityId;

    public void NotifyPlayerUnavailable(int playerEntityId)
    {
        for (int i = 0; i < activeMonsters.Count; i++)
            activeMonsters[i].ClearCombatTargetIfMatching(playerEntityId);
    }

    public void InitializeSpawns(long initialTick)
    {
        foreach (var slot in slotList)
        {
            while (slot.ActiveCount < slot.Config.MaximumInstances)
            {
                if (!TrySpawnInSlot(slot, initialTick, out _))
                    break;
            }
        }
    }

    public List<MonsterInstance> GetMonstersOnMap(string mapId)
    {
        var result = new List<MonsterInstance>();
        for (int i = 0; i < activeMonsters.Count; i++)
        {
            if (activeMonsters[i].Map.Id == mapId)
                result.Add(activeMonsters[i]);
        }
        return result;
    }

    public bool TryGetMonster(int entityId, out MonsterInstance? monster) =>
        byEntityId.TryGetValue(entityId, out monster);

    public bool TrySpawnOnSlotAdmin(string spawnPointId, long tick, out MonsterWorldEvent? evt)
    {
        evt = null;
        if (!slots.TryGetValue(spawnPointId, out var slot))
        {
            log($"MONSTER_SPAWN_DENIED slot={spawnPointId} reason=unknown_slot");
            return false;
        }
        if (slot.ActiveCount + slot.PendingRespawnTimers.Count >= slot.Config.MaximumInstances)
        {
            log($"MONSTER_SPAWN_DENIED slot={spawnPointId} reason=max_instances active={slot.ActiveCount} pending={slot.PendingRespawnTimers.Count} max={slot.Config.MaximumInstances}");
            return false;
        }
        if (!TrySpawnInSlot(slot, tick, out var created) || created == null)
            return false;
        evt = new MonsterWorldEvent(MonsterEventKind.Spawn, created.Map.Id, created.FormatSpawn(tick));
        return true;
    }

    public bool TryDespawn(int entityId, string reason, long tick, out MonsterWorldEvent? evt)
    {
        evt = null;
        if (!byEntityId.Remove(entityId, out var monster))
            return false;

        activeMonsters.Remove(monster);
        if (slots.TryGetValue(monster.SpawnConfig.SpawnPointId, out var slot))
        {
            slot.ActiveCount = Math.Max(0, slot.ActiveCount - 1);
            if (slot.ActiveCount + slot.PendingRespawnTimers.Count < slot.Config.MaximumInstances)
            {
                float delay = options.RespawnDelayOverrideSeconds ?? slot.Config.RespawnDelaySeconds;
                slot.PendingRespawnTimers.Add(Math.Max(0.05f, delay));
            }
        }

        string line = monster.FormatDespawn(reason, tick);
        evt = new MonsterWorldEvent(MonsterEventKind.Despawn, monster.Map.Id, line);
        log($"MONSTER_DESPAWN id={monster.EntityId} def={monster.Definition.MonsterDefinitionId} map={monster.Map.Id} reason={reason} gen={monster.SpawnGeneration}");
        return true;
    }

    public bool TryDisplaceAdmin(int entityId, float x, float z, long tick, out MonsterWorldEvent? evt)
    {
        evt = null;
        if (!byEntityId.TryGetValue(entityId, out var monster))
            return false;
        if (!monster.TryAdminDisplace(new Vector2(x, z)))
            return false;
        if (monster.IsOutsideWanderRadius)
            monster.EnterReturn();
        monster.MarkBroadcasted();
        evt = new MonsterWorldEvent(MonsterEventKind.Update, monster.Map.Id, monster.FormatUpdate(tick));
        log($"MONSTER_DISPLACE id={monster.EntityId} map={monster.Map.Id} pos=({monster.CurrentPosition.X:F4},{monster.CurrentPosition.Y:F4}) state={MonsterProtocol.FormatAiState(monster.AiState)}");
        return true;
    }

    public List<MonsterWorldEvent>? Step(
        float elapsedSeconds,
        Func<long> allocateTick,
        Func<int, string, (bool Valid, Vector2 Position)>? resolveTargetPlayer = null,
        Action<MonsterInstance, int>? onMonsterAttackReady = null)
    {
        if (!WorldProtocol.IsFinite(elapsedSeconds) || elapsedSeconds <= 0f)
            return null;

        float dt = Math.Min(elapsedSeconds, 0.25f);
        List<MonsterWorldEvent>? events = null;
        long? tickForStep = null;

        long GetTick()
        {
            if (!tickForStep.HasValue) tickForStep = allocateTick();
            return tickForStep.Value;
        }

        // 1. Advance controlled respawn timers without exceeding MaximumInstances.
        for (int s = 0; s < slotList.Count; s++)
        {
            var slot = slotList[s];
            for (int i = slot.PendingRespawnTimers.Count - 1; i >= 0; i--)
            {
                slot.PendingRespawnTimers[i] -= dt;
                if (slot.PendingRespawnTimers[i] <= 0f)
                {
                    slot.PendingRespawnTimers.RemoveAt(i);
                    if (slot.ActiveCount < slot.Config.MaximumInstances)
                    {
                        long t = GetTick();
                        if (TrySpawnInSlot(slot, t, out var spawned) && spawned != null)
                        {
                            events ??= new List<MonsterWorldEvent>();
                            events.Add(new MonsterWorldEvent(MonsterEventKind.Spawn, spawned.Map.Id, spawned.FormatSpawn(t)));
                        }
                    }
                }
            }
        }

        // 2. Advance bounded subset of active monsters per tick (prevents CPU spikes or busy loops).
        int count = activeMonsters.Count;
        if (count == 0) return events;

        int budget = Math.Min(count, Math.Max(1, options.MaxAiUpdatesPerTick));
        if (aiCursor >= count) aiCursor = 0;

        for (int processed = 0; processed < budget; processed++)
        {
            if (activeMonsters.Count == 0) break;
            int idx = (aiCursor + processed) % activeMonsters.Count;
            var monster = activeMonsters[idx];
            if (monster.IsDead) continue;
            var prevState = monster.AiState;
            monster.StepAi(dt, PickWanderTarget, NextIdleSeconds, resolveTargetPlayer, onMonsterAttackReady);

            if (monster.AiState != prevState)
            {
                log($"MONSTER_AI id={monster.EntityId} map={monster.Map.Id} {MonsterProtocol.FormatAiState(prevState)}->{MonsterProtocol.FormatAiState(monster.AiState)} pos=({monster.CurrentPosition.X:F4},{monster.CurrentPosition.Y:F4}) target=({monster.MovementTarget.X:F4},{monster.MovementTarget.Y:F4})");
            }

            if (monster.HasBroadcastDelta())
            {
                long t = GetTick();
                events ??= new List<MonsterWorldEvent>();
                events.Add(new MonsterWorldEvent(MonsterEventKind.Update, monster.Map.Id, monster.FormatUpdate(t)));
                monster.MarkBroadcasted();
            }
        }

        aiCursor = activeMonsters.Count > 0 ? (aiCursor + budget) % activeMonsters.Count : 0;
        return events;
    }

    private bool TrySpawnInSlot(SpawnSlot slot, long tick, out MonsterInstance? created)
    {
        created = null;
        if (slot.ActiveCount >= slot.Config.MaximumInstances)
            return false;

        Vector2 spawnPos = PickSafeSpawnPosition(slot.Map, slot.Config);
        int entityId = ++nextMonsterEntityId;
        if (byEntityId.ContainsKey(entityId))
            throw new InvalidOperationException($"Duplicate monster entity ID: {entityId}");

        slot.NextGeneration++;
        float initialIdle = NextIdleSeconds();
        var monster = new MonsterInstance(
            entityId,
            slot.Definition,
            slot.Config,
            slot.Map,
            spawnPos,
            slot.NextGeneration,
            initialIdle);

        byEntityId.Add(entityId, monster);
        activeMonsters.Add(monster);
        slot.ActiveCount++;
        monster.MarkBroadcasted();
        created = monster;

        log($"MONSTER_SPAWN id={monster.EntityId} def={monster.Definition.MonsterDefinitionId} slot={slot.Config.SpawnPointId} map={monster.Map.Id} pos=({spawnPos.X:F4},{spawnPos.Y:F4}) gen={monster.SpawnGeneration} tick={tick}");
        return true;
    }

    private Vector2 PickSafeSpawnPosition(Map map, MonsterSpawnConfig cfg)
    {
        if (cfg.SpawnRadius > 0.01f)
        {
            for (int attempt = 0; attempt < 12; attempt++)
            {
                double angle = rng.NextDouble() * Math.PI * 2d;
                double dist = Math.Sqrt(rng.NextDouble()) * cfg.SpawnRadius;
                var candidate = new Vector2(
                    cfg.Position.X + (float)(Math.Cos(angle) * dist),
                    cfg.Position.Y + (float)(Math.Sin(angle) * dist));
                if (map.SafeSpawn(candidate))
                    return candidate;
            }
        }
        return cfg.Position;
    }

    private Vector2? PickWanderTarget(MonsterInstance monster)
    {
        float minStep = Math.Min(0.8f, monster.SpawnConfig.WanderRadius * 0.4f);
        float maxRadius = monster.SpawnConfig.WanderRadius * 0.92f;

        for (int attempt = 0; attempt < 14; attempt++)
        {
            double angle = rng.NextDouble() * Math.PI * 2d;
            double dist = Math.Sqrt(rng.NextDouble()) * maxRadius;
            var candidate = new Vector2(
                monster.SpawnPosition.X + (float)(Math.Cos(angle) * dist),
                monster.SpawnPosition.Y + (float)(Math.Sin(angle) * dist));

            if (!monster.IsValidWalkPoint(candidate))
                continue;
            if (Vector2.Distance(monster.CurrentPosition, candidate) < minStep)
                continue;
            if (SegmentCrossesGate(monster.Map, monster.CurrentPosition, candidate))
                continue;
            return candidate;
        }

        if (Vector2.Distance(monster.CurrentPosition, monster.SpawnPosition) > 0.2f &&
            monster.IsValidWalkPoint(monster.SpawnPosition) &&
            !SegmentCrossesGate(monster.Map, monster.CurrentPosition, monster.SpawnPosition))
        {
            return monster.SpawnPosition;
        }

        return null;
    }

    private static bool SegmentCrossesGate(Map map, Vector2 start, Vector2 end)
    {
        float length = Vector2.Distance(start, end);
        int steps = Math.Max(1, (int)Math.Ceiling(length / 0.25f));
        for (int i = 1; i <= steps; i++)
        {
            Vector2 sample = Vector2.Lerp(start, end, (float)i / steps);
            if (!map.Contains(sample) || map.AtGate(sample))
                return true;
        }
        return false;
    }

    private float NextIdleSeconds()
    {
        float min = Math.Max(0.05f, options.IdleMinSeconds);
        float max = Math.Max(min, options.IdleMaxSeconds);
        if (Math.Abs(max - min) < 0.001f) return min;
        return min + (float)rng.NextDouble() * (max - min);
    }
}
