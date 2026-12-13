using System;
using System.Globalization;

namespace Eternal.Shared
{
    // PROVISIONAL_TEST_VALUE: temporary prototype combat parameters (approved by SAN for Phase 007-C, NOT final balance).
    public static class CombatConstants
    {
        public const float PlayerAttackRange = 1.8f;
        public const float PlayerApproachStopDistance = 1.4f;
        public const float PlayerAttackIntervalSeconds = 1.0f;
        public const int MinimumDamage = 1;
        public const string RespawnMapId = "Map_A";
    }

    // Pure server-authoritative combat math (zero Unity API).
    public static class CombatCalculator
    {
        // PROVISIONAL_TEST_VALUE per ADR-003 D4: Damage = max(1, Attacker.ATK - Target.DEF).
        public static int ComputeMeleeDamage(int attackerAttack, int targetDefense)
        {
            int raw = attackerAttack - targetDefense;
            return raw < CombatConstants.MinimumDamage ? CombatConstants.MinimumDamage : raw;
        }
    }

    public sealed class CombatTargetNotice
    {
        public int AttackerEntityId { get; }
        public int TargetEntityId { get; }
        public int TargetGeneration { get; }
        public string MapId { get; }
        public long Tick { get; }

        public CombatTargetNotice(int attackerEntityId, int targetEntityId, int targetGeneration, string mapId, long tick)
        {
            AttackerEntityId = attackerEntityId;
            TargetEntityId = targetEntityId;
            TargetGeneration = targetGeneration;
            MapId = mapId;
            Tick = tick;
        }
    }

    public sealed class CombatDamageNotice
    {
        public long EventId { get; }
        public int AttackerEntityId { get; }
        public int TargetEntityId { get; }
        public int TargetGeneration { get; }
        public int Damage { get; }
        public int TargetHp { get; }
        public int TargetMaxHp { get; }
        public string MapId { get; }
        public long Tick { get; }

        public CombatDamageNotice(
            long eventId,
            int attackerEntityId,
            int targetEntityId,
            int targetGeneration,
            int damage,
            int targetHp,
            int targetMaxHp,
            string mapId,
            long tick)
        {
            EventId = eventId;
            AttackerEntityId = attackerEntityId;
            TargetEntityId = targetEntityId;
            TargetGeneration = targetGeneration;
            Damage = damage;
            TargetHp = targetHp;
            TargetMaxHp = targetMaxHp;
            MapId = mapId;
            Tick = tick;
        }
    }

    public sealed class CombatDeathNotice
    {
        public long EventId { get; }
        public long OutcomeId { get; }
        public int EntityId { get; }
        public int EntityGeneration { get; }
        public int KillerEntityId { get; }
        public string MapId { get; }
        public long Tick { get; }

        public CombatDeathNotice(
            long eventId,
            long outcomeId,
            int entityId,
            int entityGeneration,
            int killerEntityId,
            string mapId,
            long tick)
        {
            EventId = eventId;
            OutcomeId = outcomeId;
            EntityId = entityId;
            EntityGeneration = entityGeneration;
            KillerEntityId = killerEntityId;
            MapId = mapId;
            Tick = tick;
        }
    }

    public sealed class CombatHpNotice
    {
        public int EntityId { get; }
        public int EntityGeneration { get; }
        public int CurrentHp { get; }
        public int MaxHp { get; }
        public bool IsDead { get; }
        public string MapId { get; }
        public long Tick { get; }

        public CombatHpNotice(int entityId, int entityGeneration, int currentHp, int maxHp, bool isDead, string mapId, long tick)
        {
            EntityId = entityId;
            EntityGeneration = entityGeneration;
            CurrentHp = currentHp;
            MaxHp = maxHp;
            IsDead = isDead;
            MapId = mapId;
            Tick = tick;
        }
    }

    public sealed class PlayerRespawnNotice
    {
        public long EventId { get; }
        public int EntityId { get; }
        public string MapId { get; }
        public int Generation { get; }
        public float X { get; }
        public float Z { get; }
        public int CurrentHp { get; }
        public int MaxHp { get; }
        public int CurrentSp { get; }
        public int MaxSp { get; }
        public long Tick { get; }

        public PlayerRespawnNotice(
            long eventId,
            int entityId,
            string mapId,
            int generation,
            float x,
            float z,
            int currentHp,
            int maxHp,
            int currentSp,
            int maxSp,
            long tick)
        {
            EventId = eventId;
            EntityId = entityId;
            MapId = mapId;
            Generation = generation;
            X = x;
            Z = z;
            CurrentHp = currentHp;
            MaxHp = maxHp;
            CurrentSp = currentSp;
            MaxSp = maxSp;
            Tick = tick;
        }
    }

    // Typed TCP v1 combat message contracts (<= 256 ASCII bytes per line).
    public static class CombatProtocol
    {
        // Client -> Server verbs (intent only; NEVER accepts damage or HP values)
        public const string AttackVerb = "ATTACK";
        public const string CancelAttackVerb = "CANCEL_ATTACK";
        public const string RespawnVerb = "RESPAWN";

        // Server -> Client prefixes
        public const string TargetPrefix = "CTARGET";
        public const string DamagePrefix = "CDMG";
        public const string DeathPrefix = "CDEATH";
        public const string HpPrefix = "CHP";
        public const string RespawnPrefix = "PRESPAWN";
        public const string CombatErrPrefix = "COMBAT_ERR";

        // Rejection codes
        public const string ErrDead = "DEAD";
        public const string ErrNotDead = "NOT_DEAD";
        public const string ErrTargetNotFound = "TARGET_NOT_FOUND";
        public const string ErrTargetDead = "TARGET_DEAD";
        public const string ErrWrongMap = "WRONG_MAP";
        public const string ErrStaleTarget = "STALE_TARGET";
        public const string ErrSafeZone = "SAFE_ZONE";
        public const string ErrPvpDisabled = "PVP_DISABLED";
        public const string ErrInvalidTarget = "INVALID_TARGET";
        public const string ErrInvalid = "INVALID";

        private static readonly string[] ForbiddenClientVerbs =
        {
            "DAMAGE", "CDMG", "CDEATH", "CHP", "PRESPAWN", "CTARGET",
            "SET_DAMAGE", "DEAL_DAMAGE", "KILL", "KILL_MONSTER", "KILL_PLAYER",
            "FORCE_RESPAWN", "HEAL", "SELF_HEAL", "ATTACK_RESULT"
        };

        public static bool IsForbiddenClientCombatMutation(string message)
        {
            if (string.IsNullOrEmpty(message)) return false;
            int space = message.IndexOf(' ');
            string verb = space < 0 ? message : message.Substring(0, space);
            if (verb.StartsWith("COMBAT_SET", StringComparison.Ordinal))
                return true;
            for (int i = 0; i < ForbiddenClientVerbs.Length; i++)
                if (string.Equals(verb, ForbiddenClientVerbs[i], StringComparison.Ordinal))
                    return true;
            return false;
        }

        public static string FormatAttack(int targetEntityId, int targetGeneration) =>
            FormattableString.Invariant($"{AttackVerb} {targetEntityId} {targetGeneration}");

        public static bool TryParseAttack(string line, out int targetEntityId, out int targetGeneration)
        {
            targetEntityId = 0;
            targetGeneration = 0;
            var p = line.Split(' ');
            if (p.Length != 3 || p[0] != AttackVerb) return false;
            return TryPositiveInt(p[1], out targetEntityId) && TryNonNegInt(p[2], out targetGeneration);
        }

        public static string FormatTarget(int attackerEntityId, int targetEntityId, int targetGeneration, string mapId, long tick) =>
            FormattableString.Invariant($"{TargetPrefix} {attackerEntityId} {targetEntityId} {targetGeneration} {mapId} {tick}");

        public static string FormatDamage(
            long eventId, int attackerEntityId, int targetEntityId, int targetGeneration,
            int damage, int targetHp, int targetMaxHp, string mapId, long tick) =>
            FormattableString.Invariant(
                $"{DamagePrefix} {eventId} {attackerEntityId} {targetEntityId} {targetGeneration} {damage} {targetHp} {targetMaxHp} {mapId} {tick}");

        public static string FormatDeath(
            long eventId, long outcomeId, int entityId, int entityGeneration, int killerEntityId, string mapId, long tick) =>
            FormattableString.Invariant(
                $"{DeathPrefix} {eventId} {outcomeId} {entityId} {entityGeneration} {killerEntityId} {mapId} {tick}");

        public static string FormatHp(
            int entityId, int entityGeneration, int currentHp, int maxHp, bool isDead, string mapId, long tick) =>
            FormattableString.Invariant(
                $"{HpPrefix} {entityId} {entityGeneration} {currentHp} {maxHp} {(isDead ? 1 : 0)} {mapId} {tick}");

        public static string FormatRespawn(
            long eventId, int entityId, string mapId, int generation, float x, float z,
            int currentHp, int maxHp, int currentSp, int maxSp, long tick) =>
            FormattableString.Invariant(
                $"{RespawnPrefix} {eventId} {entityId} {mapId} {generation} {x:F4} {z:F4} {currentHp} {maxHp} {currentSp} {maxSp} {tick}");

        public static string FormatCombatErr(string code) => $"{CombatErrPrefix} {code}";

        public static bool TryParseTarget(string line, out CombatTargetNotice notice)
        {
            notice = null;
            var p = line.Split(' ');
            if (p.Length != 6 || p[0] != TargetPrefix) return false;
            if (!TryPositiveInt(p[1], out int attackerId) ||
                !TryNonNegInt(p[2], out int targetId) ||
                !TryNonNegInt(p[3], out int targetGen) ||
                !Map.All.ContainsKey(p[4]) ||
                !TryNonNegLong(p[5], out long tick))
                return false;
            notice = new CombatTargetNotice(attackerId, targetId, targetGen, p[4], tick);
            return true;
        }

        public static bool TryParseDamage(string line, out CombatDamageNotice notice)
        {
            notice = null;
            var p = line.Split(' ');
            if (p.Length != 10 || p[0] != DamagePrefix) return false;
            if (!TryPositiveLong(p[1], out long eventId) ||
                !TryPositiveInt(p[2], out int attackerId) ||
                !TryPositiveInt(p[3], out int targetId) ||
                !TryNonNegInt(p[4], out int targetGen) ||
                !TryPositiveInt(p[5], out int dmg) ||
                !TryNonNegInt(p[6], out int hp) ||
                !TryPositiveInt(p[7], out int maxHp) || hp > maxHp ||
                !Map.All.ContainsKey(p[8]) ||
                !TryNonNegLong(p[9], out long tick))
                return false;
            notice = new CombatDamageNotice(eventId, attackerId, targetId, targetGen, dmg, hp, maxHp, p[8], tick);
            return true;
        }

        public static bool TryParseDeath(string line, out CombatDeathNotice notice)
        {
            notice = null;
            var p = line.Split(' ');
            if (p.Length != 8 || p[0] != DeathPrefix) return false;
            if (!TryPositiveLong(p[1], out long eventId) ||
                !TryPositiveLong(p[2], out long outcomeId) ||
                !TryPositiveInt(p[3], out int entityId) ||
                !TryNonNegInt(p[4], out int entityGen) ||
                !TryNonNegInt(p[5], out int killerId) ||
                !Map.All.ContainsKey(p[6]) ||
                !TryNonNegLong(p[7], out long tick))
                return false;
            notice = new CombatDeathNotice(eventId, outcomeId, entityId, entityGen, killerId, p[6], tick);
            return true;
        }

        public static bool TryParseHp(string line, out CombatHpNotice notice)
        {
            notice = null;
            var p = line.Split(' ');
            if (p.Length != 8 || p[0] != HpPrefix) return false;
            if (!TryPositiveInt(p[1], out int entityId) ||
                !TryNonNegInt(p[2], out int entityGen) ||
                !TryNonNegInt(p[3], out int hp) ||
                !TryPositiveInt(p[4], out int maxHp) || hp > maxHp ||
                !TryBit(p[5], out bool isDead) ||
                !Map.All.ContainsKey(p[6]) ||
                !TryNonNegLong(p[7], out long tick))
                return false;
            notice = new CombatHpNotice(entityId, entityGen, hp, maxHp, isDead, p[6], tick);
            return true;
        }

        public static bool TryParseRespawn(string line, out PlayerRespawnNotice notice)
        {
            notice = null;
            var p = line.Split(' ');
            if (p.Length != 12 || p[0] != RespawnPrefix) return false;
            if (!TryPositiveLong(p[1], out long eventId) ||
                !TryPositiveInt(p[2], out int entityId) ||
                !Map.All.ContainsKey(p[3]) ||
                !TryNonNegInt(p[4], out int gen) ||
                !TryFinite(p[5], out float x) ||
                !TryFinite(p[6], out float z) ||
                !TryNonNegInt(p[7], out int hp) ||
                !TryPositiveInt(p[8], out int maxHp) || hp > maxHp ||
                !TryNonNegInt(p[9], out int sp) ||
                !TryNonNegInt(p[10], out int maxSp) || sp > maxSp ||
                !TryNonNegLong(p[11], out long tick))
                return false;
            notice = new PlayerRespawnNotice(eventId, entityId, p[3], gen, x, z, hp, maxHp, sp, maxSp, tick);
            return true;
        }

        public static bool TryParseCombatErr(string line, out string code)
        {
            code = string.Empty;
            var p = line.Split(' ');
            if (p.Length != 2 || p[0] != CombatErrPrefix || string.IsNullOrEmpty(p[1])) return false;
            code = p[1];
            return true;
        }

        private static bool TryPositiveInt(string s, out int v) =>
            int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out v) && v > 0;

        private static bool TryNonNegInt(string s, out int v) =>
            int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out v) && v >= 0;

        private static bool TryPositiveLong(string s, out long v) =>
            long.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out v) && v > 0;

        private static bool TryNonNegLong(string s, out long v) =>
            long.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out v) && v >= 0;

        private static bool TryFinite(string s, out float v) =>
            float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && WorldProtocol.IsFinite(v);

        private static bool TryBit(string s, out bool v)
        {
            if (s == "1") { v = true; return true; }
            if (s == "0") { v = false; return true; }
            v = false;
            return false;
        }
    }
}
