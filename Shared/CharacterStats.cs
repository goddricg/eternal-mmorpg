using System;
using System.Collections.Generic;
using System.Globalization;

namespace Eternal.Shared
{
    public sealed class CharacterClassDefinition
    {
        public string ClassId { get; }
        public string DisplayName { get; }
        public BaseStats StarterStats { get; }

        public CharacterClassDefinition(string classId, string displayName, BaseStats starterStats)
        {
            ClassId = classId;
            DisplayName = displayName;
            StarterStats = starterStats;
        }
    }

    // Immutable static registry of character classes (extensible for Phase 009 Blade/Spear Cadets).
    public static class CharacterClassCatalog
    {
        public const string VillagerId = "villager";

        // PROVISIONAL_TEST_VALUE: starter stats are temporary prototype test defaults (not locked final balance).
        public static readonly BaseStats VillagerStarterStats = new BaseStats(5, 5, 5, 5, 5, 5);

        public static readonly IReadOnlyDictionary<string, CharacterClassDefinition> All =
            new Dictionary<string, CharacterClassDefinition>(StringComparer.Ordinal)
            {
                [VillagerId] = new CharacterClassDefinition(VillagerId, "Villager", VillagerStarterStats)
            };

        public static bool IsValid(string classId) =>
            !string.IsNullOrEmpty(classId) && All.ContainsKey(classId);

        public static string DisplayNameOf(string classId) =>
            !string.IsNullOrEmpty(classId) && All.TryGetValue(classId, out var def) ? def.DisplayName : "Villager";
    }

    public readonly struct BaseStats
    {
        public const int MinValue = 1;
        public const int MaxValue = 999;

        public int Str { get; }
        public int Agi { get; }
        public int Vit { get; }
        public int Int { get; }
        public int Dex { get; }
        public int Luk { get; }

        public BaseStats(int str, int agi, int vit, int intel, int dex, int luk)
        {
            Str = str;
            Agi = agi;
            Vit = vit;
            Int = intel;
            Dex = dex;
            Luk = luk;
        }
    }

    public readonly struct DerivedStats
    {
        public int MaxHp { get; }
        public int MaxSp { get; }
        public int Attack { get; }
        public int Defense { get; }
        public float MoveSpeed { get; }

        public DerivedStats(int maxHp, int maxSp, int attack, int defense, float moveSpeed)
        {
            MaxHp = maxHp;
            MaxSp = maxSp;
            Attack = attack;
            Defense = defense;
            MoveSpeed = moveSpeed;
        }
    }

    // Pure server-authoritative derived stats calculator (no Unity dependencies).
    public static class StatCalculator
    {
        public const int MinLevel = 1;
        public const int MaxLevel = 99;

        // PROVISIONAL_TEST_VALUE: derived stat formulas are temporary prototype formulas per ADR-003.
        public static DerivedStats Compute(string classId, int level, BaseStats b)
        {
            int lv = Math.Max(MinLevel, Math.Min(MaxLevel, level));
            int maxHp = Math.Max(1, 100 + (lv - 1) * 15 + b.Vit * 10);
            int maxSp = Math.Max(0, 30 + (lv - 1) * 5 + b.Int * 6);
            int atk = Math.Max(1, 5 + b.Str * 2 + b.Dex / 2);
            int def = Math.Max(0, 2 + b.Vit + b.Agi / 2);
            return new DerivedStats(maxHp, maxSp, atk, def, Protocol.MoveSpeed);
        }

        public static int Clamp(int value, int min, int max) =>
            value < min ? min : (value > max ? max : value);
    }

    public sealed class CharacterStatsSnapshot
    {
        public string CharacterId { get; }
        public string ClassId { get; }
        public int Level { get; }
        public int CurrentHp { get; }
        public int MaxHp { get; }
        public int CurrentSp { get; }
        public int MaxSp { get; }
        public BaseStats Base { get; }
        public DerivedStats Derived { get; }

        public CharacterStatsSnapshot(
            string characterId,
            string classId,
            int level,
            int currentHp,
            int currentSp,
            BaseStats baseStats,
            DerivedStats derived)
        {
            CharacterId = characterId;
            ClassId = classId;
            Level = level;
            CurrentHp = currentHp;
            MaxHp = derived.MaxHp;
            CurrentSp = currentSp;
            MaxSp = derived.MaxSp;
            Base = baseStats;
            Derived = derived;
        }
    }

    public static class StatsProtocol
    {
        public const string GetStatsVerb = "GET_STATS";
        public const string StatsPrefix = "STATS";

        private static readonly string[] ForbiddenClientVerbs =
        {
            "SET_STAT", "SET_HP", "SET_SP", "SET_LEVEL", "ADD_STAT", "STAT_MOD", "STATS", "EXP", "ADD_EXP", "SET_EXP", "GAIN_EXP", "LEVEL_UP", "REWARD", "CLAIM_REWARD", "GRANT_REWARD", "EXP_GAIN", "PROGRESSION_STATE"
        };

        public static bool IsForbiddenClientStatMutation(string message)
        {
            if (string.IsNullOrEmpty(message)) return false;
            int space = message.IndexOf(' ');
            string verb = space < 0 ? message : message.Substring(0, space);
            for (int i = 0; i < ForbiddenClientVerbs.Length; i++)
                if (string.Equals(verb, ForbiddenClientVerbs[i], StringComparison.Ordinal))
                    return true;
            return false;
        }

        public static string FormatStats(CharacterStatsSnapshot s) =>
            FormattableString.Invariant(
                $"{StatsPrefix} {s.CharacterId} {s.ClassId} {s.Level} {s.CurrentHp} {s.MaxHp} {s.CurrentSp} {s.MaxSp} {s.Base.Str} {s.Base.Agi} {s.Base.Vit} {s.Base.Int} {s.Base.Dex} {s.Base.Luk} {s.Derived.Attack} {s.Derived.Defense}");

        public static bool TryParseStats(string line, out CharacterStatsSnapshot snapshot)
        {
            snapshot = null;
            var p = line.Split(' ');
            if (p.Length != 16 || p[0] != StatsPrefix) return false;
            if (!Guid.TryParseExact(p[1], "N", out _) ||
                !CharacterClassCatalog.IsValid(p[2]) ||
                !TryNonNeg(p[3], out int lv) || lv < StatCalculator.MinLevel || lv > StatCalculator.MaxLevel ||
                !TryNonNeg(p[4], out int curHp) ||
                !TryNonNeg(p[5], out int maxHp) || maxHp < 1 || curHp > maxHp ||
                !TryNonNeg(p[6], out int curSp) ||
                !TryNonNeg(p[7], out int maxSp) || curSp > maxSp ||
                !TryStat(p[8], out int str) ||
                !TryStat(p[9], out int agi) ||
                !TryStat(p[10], out int vit) ||
                !TryStat(p[11], out int intel) ||
                !TryStat(p[12], out int dex) ||
                !TryStat(p[13], out int luk) ||
                !TryNonNeg(p[14], out int atk) ||
                !TryNonNeg(p[15], out int def))
                return false;

            var baseStats = new BaseStats(str, agi, vit, intel, dex, luk);
            var derived = new DerivedStats(maxHp, maxSp, atk, def, Protocol.MoveSpeed);
            snapshot = new CharacterStatsSnapshot(p[1], p[2], lv, curHp, curSp, baseStats, derived);
            return true;
        }

        private static bool TryNonNeg(string s, out int v) =>
            int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out v) && v >= 0;

        private static bool TryStat(string s, out int v) =>
            int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out v) &&
            v >= BaseStats.MinValue && v <= BaseStats.MaxValue;
    }
}
