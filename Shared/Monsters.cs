using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;

namespace Eternal.Shared
{
    public enum MonsterBehaviorType
    {
        PassiveWander = 0,
        PassiveRetaliatory = 1
    }

    public enum MonsterAiState
    {
        Idle = 0,
        Wander = 1,
        Return = 2,
        Chase = 3,
        Attack = 4,
        Dead = 5
    }

    // Static monster definition (Layer 1 of ADR-003). Pure .NET Standard 2.1, zero Unity API.
    public sealed class MonsterDefinition
    {
        public string MonsterDefinitionId { get; }
        public string DisplayName { get; }
        public int BaseLevel { get; }
        public BaseStats BaseStats { get; }
        public int MaxHp { get; }
        public int Attack { get; }
        public int Defense { get; }
        public float MoveSpeed { get; }
        public float AttackRange { get; }
        public float AttackIntervalSeconds { get; }
        public float CombatLeashRadius { get; }
        public MonsterBehaviorType BehaviorType { get; }
        public string LootTableId { get; }
        public bool IsProvisionalTestValue { get; }

        public MonsterDefinition(
            string monsterDefinitionId,
            string displayName,
            int baseLevel,
            BaseStats baseStats,
            int maxHp,
            int attack,
            int defense,
            float moveSpeed,
            MonsterBehaviorType behaviorType,
            float attackRange = 1.8f,
            float attackIntervalSeconds = 1.0f,
            float combatLeashRadius = 5.5f,
            string lootTableId = null,
            bool isProvisionalTestValue = true)
        {
            MonsterDefinitionId = monsterDefinitionId;
            DisplayName = displayName;
            BaseLevel = baseLevel;
            BaseStats = baseStats;
            MaxHp = maxHp;
            Attack = attack;
            Defense = defense;
            MoveSpeed = moveSpeed;
            AttackRange = attackRange;
            AttackIntervalSeconds = attackIntervalSeconds;
            CombatLeashRadius = combatLeashRadius;
            BehaviorType = behaviorType;
            LootTableId = lootTableId;
            IsProvisionalTestValue = isProvisionalTestValue;
        }

        public bool IsValid(out string reason)
        {
            if (!IsSafeWireToken(MonsterDefinitionId)) { reason = "Invalid MonsterDefinitionId"; return false; }
            if (!IsSafeWireToken(DisplayName)) { reason = "Invalid DisplayName"; return false; }
            if (BaseLevel < StatCalculator.MinLevel || BaseLevel > StatCalculator.MaxLevel) { reason = "BaseLevel out of range"; return false; }
            if (!IsValidBaseStat(BaseStats.Str) || !IsValidBaseStat(BaseStats.Agi) ||
                !IsValidBaseStat(BaseStats.Vit) || !IsValidBaseStat(BaseStats.Int) ||
                !IsValidBaseStat(BaseStats.Dex) || !IsValidBaseStat(BaseStats.Luk))
            {
                reason = "BaseStats out of range";
                return false;
            }
            if (MaxHp < 1) { reason = "MaxHp must be >= 1"; return false; }
            if (Attack < 1) { reason = "Attack must be >= 1"; return false; }
            if (Defense < 0) { reason = "Defense must be >= 0"; return false; }
            if (!WorldProtocol.IsFinite(MoveSpeed) || MoveSpeed <= 0f || MoveSpeed > 20f) { reason = "MoveSpeed invalid"; return false; }
            if (!WorldProtocol.IsFinite(AttackRange) || AttackRange <= 0f || AttackRange > 20f) { reason = "AttackRange invalid"; return false; }
            if (!WorldProtocol.IsFinite(AttackIntervalSeconds) || AttackIntervalSeconds < 0.05f || AttackIntervalSeconds > 60f) { reason = "AttackIntervalSeconds invalid"; return false; }
            if (!WorldProtocol.IsFinite(CombatLeashRadius) || CombatLeashRadius <= 0f || CombatLeashRadius > 50f) { reason = "CombatLeashRadius invalid"; return false; }
            if (!string.IsNullOrEmpty(LootTableId) && !LootTableCatalog.TryGet(LootTableId, out _)) { reason = "Unknown LootTableId"; return false; }
            reason = string.Empty;
            return true;
        }

        private static bool IsValidBaseStat(int value) => value >= BaseStats.MinValue && value <= BaseStats.MaxValue;

        internal static bool IsSafeWireToken(string token)
        {
            if (string.IsNullOrEmpty(token) || token.Length > 32) return false;
            for (int i = 0; i < token.Length; i++)
            {
                char c = token[i];
                if (c < 33 || c > 126) return false;
            }
            return true;
        }
    }

    // Immutable static registry of prototype monsters (Phase 007-B: single original prototype TestMonster_001).
    public static class MonsterCatalog
    {
        public const string TestMonster001Id = "TestMonster_001";

        // PROVISIONAL_TEST_VALUE: temporary prototype test stats (not locked final game balance).
        public static readonly MonsterDefinition TestMonster001 = new MonsterDefinition(
            monsterDefinitionId: TestMonster001Id,
            displayName: "TestMonster_001",
            baseLevel: 1,
            baseStats: new BaseStats(str: 4, agi: 4, vit: 4, intel: 2, dex: 4, luk: 3),
            maxHp: 120,
            attack: 12,
            defense: 4,
            moveSpeed: 2.2f,
            behaviorType: MonsterBehaviorType.PassiveRetaliatory,
            attackRange: 1.8f,
            attackIntervalSeconds: 1.0f,
            combatLeashRadius: 5.5f,
            lootTableId: LootTableCatalog.TestMonster001LootId,
            isProvisionalTestValue: true);

        public static readonly IReadOnlyDictionary<string, MonsterDefinition> All =
            new Dictionary<string, MonsterDefinition>(StringComparer.Ordinal)
            {
                [TestMonster001Id] = TestMonster001
            };

        public static bool TryGet(string definitionId, out MonsterDefinition definition)
        {
            definition = null;
            return !string.IsNullOrEmpty(definitionId) && All.TryGetValue(definitionId, out definition);
        }

        public static void ValidateAll()
        {
            if (All.Count == 0)
                throw new InvalidOperationException("MonsterCatalog cannot be empty.");
            foreach (var kv in All)
            {
                if (kv.Key != kv.Value.MonsterDefinitionId)
                    throw new InvalidOperationException($"MonsterCatalog key mismatch: {kv.Key}");
                if (!kv.Value.IsValid(out string reason))
                    throw new InvalidOperationException($"Invalid MonsterDefinition {kv.Key}: {reason}");
            }
        }
    }

    // Static spawn point configuration (prototype test layout; not final world map layout).
    public sealed class MonsterSpawnConfig
    {
        public string SpawnPointId { get; }
        public string MonsterDefinitionId { get; }
        public string MapId { get; }
        public Vector2 Position { get; }
        public float SpawnRadius { get; }
        public float WanderRadius { get; }
        public int MaximumInstances { get; }
        public float RespawnDelaySeconds { get; }

        public MonsterSpawnConfig(
            string spawnPointId,
            string monsterDefinitionId,
            string mapId,
            Vector2 position,
            float spawnRadius,
            float wanderRadius,
            int maximumInstances,
            float respawnDelaySeconds)
        {
            SpawnPointId = spawnPointId;
            MonsterDefinitionId = monsterDefinitionId;
            MapId = mapId;
            Position = position;
            SpawnRadius = spawnRadius;
            WanderRadius = wanderRadius;
            MaximumInstances = maximumInstances;
            RespawnDelaySeconds = respawnDelaySeconds;
        }

        public bool IsValid(out string reason)
        {
            if (!MonsterDefinition.IsSafeWireToken(SpawnPointId)) { reason = "Invalid SpawnPointId"; return false; }
            if (!MonsterCatalog.TryGet(MonsterDefinitionId, out _)) { reason = "Unknown MonsterDefinitionId"; return false; }
            if (string.IsNullOrEmpty(MapId) || !Map.All.TryGetValue(MapId, out var map)) { reason = "Unknown MapId"; return false; }
            if (!WorldProtocol.IsFinite(Position.X) || !WorldProtocol.IsFinite(Position.Y)) { reason = "Non-finite spawn position"; return false; }
            if (!map.SafeSpawn(Position)) { reason = "Spawn position outside map or on gate"; return false; }
            if (!WorldProtocol.IsFinite(SpawnRadius) || SpawnRadius < 0f) { reason = "Invalid SpawnRadius"; return false; }
            if (!WorldProtocol.IsFinite(WanderRadius) || WanderRadius < SpawnRadius || WanderRadius <= 0f) { reason = "Invalid WanderRadius"; return false; }
            if (MaximumInstances < 1) { reason = "MaximumInstances must be >= 1"; return false; }
            if (!WorldProtocol.IsFinite(RespawnDelaySeconds) || RespawnDelaySeconds < 0f) { reason = "Invalid RespawnDelaySeconds"; return false; }
            reason = string.Empty;
            return true;
        }
    }

    // Prototype test spawn registry: Map_A is safe (0 monsters); Map_B hosts two TestMonster_001 spawn points.
    public static class MonsterSpawnCatalog
    {
        public static readonly IReadOnlyList<MonsterSpawnConfig> All = new[]
        {
            new MonsterSpawnConfig(
                spawnPointId: "MapB_Spawn_01",
                monsterDefinitionId: MonsterCatalog.TestMonster001Id,
                mapId: "Map_B",
                position: new Vector2(1.5f, 2.0f),
                spawnRadius: 0.5f,
                wanderRadius: 2.8f,
                maximumInstances: 1,
                respawnDelaySeconds: 5.0f),
            new MonsterSpawnConfig(
                spawnPointId: "MapB_Spawn_02",
                monsterDefinitionId: MonsterCatalog.TestMonster001Id,
                mapId: "Map_B",
                position: new Vector2(3.0f, -2.0f),
                spawnRadius: 0.5f,
                wanderRadius: 2.8f,
                maximumInstances: 1,
                respawnDelaySeconds: 5.0f)
        };

        public static void ValidateAll()
        {
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var cfg in All)
            {
                if (!seenIds.Add(cfg.SpawnPointId))
                    throw new InvalidOperationException($"Duplicate SpawnPointId: {cfg.SpawnPointId}");
                if (!cfg.IsValid(out string reason))
                    throw new InvalidOperationException($"Invalid MonsterSpawnConfig {cfg.SpawnPointId}: {reason}");
            }
        }
    }

    public sealed class MonsterSnapshot
    {
        public int EntityId { get; }
        public string DefinitionId { get; }
        public string DisplayName { get; }
        public string MapId { get; }
        public float X { get; }
        public float Z { get; }
        public float TargetX { get; }
        public float TargetZ { get; }
        public int CurrentHp { get; }
        public int MaxHp { get; }
        public MonsterAiState AiState { get; }
        public int SpawnGeneration { get; }
        public long Tick { get; }

        public MonsterSnapshot(
            int entityId,
            string definitionId,
            string displayName,
            string mapId,
            float x,
            float z,
            float targetX,
            float targetZ,
            int currentHp,
            int maxHp,
            MonsterAiState aiState,
            int spawnGeneration,
            long tick)
        {
            EntityId = entityId;
            DefinitionId = definitionId;
            DisplayName = displayName;
            MapId = mapId;
            X = x;
            Z = z;
            TargetX = targetX;
            TargetZ = targetZ;
            CurrentHp = currentHp;
            MaxHp = maxHp;
            AiState = aiState;
            SpawnGeneration = spawnGeneration;
            Tick = tick;
        }
    }

    public sealed class MonsterDespawnNotice
    {
        public int EntityId { get; }
        public string MapId { get; }
        public string Reason { get; }
        public int SpawnGeneration { get; }
        public long Tick { get; }

        public MonsterDespawnNotice(int entityId, string mapId, string reason, int spawnGeneration, long tick)
        {
            EntityId = entityId;
            MapId = mapId;
            Reason = reason;
            SpawnGeneration = spawnGeneration;
            Tick = tick;
        }
    }

    // Typed monster network message contracts over existing TCP v1 line protocol.
    public static class MonsterProtocol
    {
        // Monster entity IDs start above this floor so they can never collide with player Entity IDs (1..99999).
        public const int EntityIdBase = 100000;

        public const string SpawnPrefix = "MSPAWN";
        public const string UpdatePrefix = "MUPDATE";
        public const string DespawnPrefix = "MDESPAWN";

        public const string ReasonLifecycle = "LIFECYCLE";
        public const string ReasonAdmin = "ADMIN";
        public const string ReasonMap = "MAP";
        public const string ReasonDeath = "DEATH";

        private static readonly string[] ForbiddenClientVerbs =
        {
            "MSPAWN", "MUPDATE", "MDESPAWN",
            "SPAWN_MONSTER", "DESPAWN_MONSTER", "MOVE_MONSTER",
            "SET_MONSTER_AI", "SET_MONSTER_POS", "SET_MONSTER_HP"
        };

        public static bool IsMonsterEntityId(int entityId) => entityId > EntityIdBase;

        public static bool IsForbiddenClientMonsterCommand(string message)
        {
            if (string.IsNullOrEmpty(message)) return false;
            int space = message.IndexOf(' ');
            string verb = space < 0 ? message : message.Substring(0, space);
            if (verb.StartsWith("MONSTER_", StringComparison.Ordinal))
                return true;
            for (int i = 0; i < ForbiddenClientVerbs.Length; i++)
                if (string.Equals(verb, ForbiddenClientVerbs[i], StringComparison.Ordinal))
                    return true;
            return false;
        }

        public static string FormatAiState(MonsterAiState state)
        {
            switch (state)
            {
                case MonsterAiState.Idle: return "IDLE";
                case MonsterAiState.Wander: return "WANDER";
                case MonsterAiState.Return: return "RETURN";
                case MonsterAiState.Chase: return "CHASE";
                case MonsterAiState.Attack: return "ATTACK";
                case MonsterAiState.Dead: return "DEAD";
                default: return "IDLE";
            }
        }

        public static bool TryParseAiState(string token, out MonsterAiState state)
        {
            if (string.Equals(token, "IDLE", StringComparison.Ordinal)) { state = MonsterAiState.Idle; return true; }
            if (string.Equals(token, "WANDER", StringComparison.Ordinal)) { state = MonsterAiState.Wander; return true; }
            if (string.Equals(token, "RETURN", StringComparison.Ordinal)) { state = MonsterAiState.Return; return true; }
            if (string.Equals(token, "CHASE", StringComparison.Ordinal)) { state = MonsterAiState.Chase; return true; }
            if (string.Equals(token, "ATTACK", StringComparison.Ordinal)) { state = MonsterAiState.Attack; return true; }
            if (string.Equals(token, "DEAD", StringComparison.Ordinal)) { state = MonsterAiState.Dead; return true; }
            state = MonsterAiState.Idle;
            return false;
        }

        public static string FormatSpawn(
            int entityId, string definitionId, string displayName, string mapId,
            float x, float z, float tx, float tz,
            int currentHp, int maxHp, MonsterAiState aiState, int spawnGeneration, long tick) =>
            FormattableString.Invariant(
                $"{SpawnPrefix} {entityId} {definitionId} {displayName} {mapId} {x:F4} {z:F4} {tx:F4} {tz:F4} {currentHp} {maxHp} {FormatAiState(aiState)} {spawnGeneration} {tick}");

        public static string FormatUpdate(
            int entityId, string mapId,
            float x, float z, float tx, float tz,
            int currentHp, int maxHp, MonsterAiState aiState, int spawnGeneration, long tick) =>
            FormattableString.Invariant(
                $"{UpdatePrefix} {entityId} {mapId} {x:F4} {z:F4} {tx:F4} {tz:F4} {currentHp} {maxHp} {FormatAiState(aiState)} {spawnGeneration} {tick}");

        public static string FormatDespawn(int entityId, string mapId, string reason, int spawnGeneration, long tick) =>
            FormattableString.Invariant(
                $"{DespawnPrefix} {entityId} {mapId} {reason} {spawnGeneration} {tick}");

        public static bool TryParseSpawn(string line, out MonsterSnapshot snapshot)
        {
            snapshot = null;
            var p = line.Split(' ');
            if (p.Length != 14 || p[0] != SpawnPrefix) return false;
            if (!TryParseMonsterId(p[1], out int id) ||
                !MonsterCatalog.TryGet(p[2], out _) ||
                !MonsterDefinition.IsSafeWireToken(p[3]) ||
                !Map.All.ContainsKey(p[4]) ||
                !TryParseFinite(p[5], out float x) ||
                !TryParseFinite(p[6], out float z) ||
                !TryParseFinite(p[7], out float tx) ||
                !TryParseFinite(p[8], out float tz) ||
                !TryParseNonNegInt(p[9], out int hp) ||
                !TryParsePositiveInt(p[10], out int maxHp) || hp > maxHp ||
                !TryParseAiState(p[11], out var aiState) ||
                !TryParsePositiveInt(p[12], out int gen) ||
                !TryParseNonNegLong(p[13], out long tick))
                return false;

            snapshot = new MonsterSnapshot(id, p[2], p[3], p[4], x, z, tx, tz, hp, maxHp, aiState, gen, tick);
            return true;
        }

        public static bool TryParseUpdate(string line, out MonsterSnapshot snapshot)
        {
            snapshot = null;
            var p = line.Split(' ');
            if (p.Length != 12 || p[0] != UpdatePrefix) return false;
            if (!TryParseMonsterId(p[1], out int id) ||
                !Map.All.ContainsKey(p[2]) ||
                !TryParseFinite(p[3], out float x) ||
                !TryParseFinite(p[4], out float z) ||
                !TryParseFinite(p[5], out float tx) ||
                !TryParseFinite(p[6], out float tz) ||
                !TryParseNonNegInt(p[7], out int hp) ||
                !TryParsePositiveInt(p[8], out int maxHp) || hp > maxHp ||
                !TryParseAiState(p[9], out var aiState) ||
                !TryParsePositiveInt(p[10], out int gen) ||
                !TryParseNonNegLong(p[11], out long tick))
                return false;

            snapshot = new MonsterSnapshot(id, string.Empty, string.Empty, p[2], x, z, tx, tz, hp, maxHp, aiState, gen, tick);
            return true;
        }

        public static bool TryParseDespawn(string line, out MonsterDespawnNotice notice)
        {
            notice = null;
            var p = line.Split(' ');
            if (p.Length != 6 || p[0] != DespawnPrefix) return false;
            if (!TryParseMonsterId(p[1], out int id) ||
                !Map.All.ContainsKey(p[2]) ||
                !MonsterDefinition.IsSafeWireToken(p[3]) ||
                !TryParsePositiveInt(p[4], out int gen) ||
                !TryParseNonNegLong(p[5], out long tick))
                return false;

            notice = new MonsterDespawnNotice(id, p[2], p[3], gen, tick);
            return true;
        }

        private static bool TryParseMonsterId(string text, out int value) =>
            int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value > EntityIdBase;

        private static bool TryParsePositiveInt(string text, out int value) =>
            int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value > 0;

        private static bool TryParseNonNegInt(string text, out int value) =>
            int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= 0;

        private static bool TryParseNonNegLong(string text, out long value) =>
            long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= 0;

        private static bool TryParseFinite(string text, out float value) =>
            float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && WorldProtocol.IsFinite(value);
    }
}
