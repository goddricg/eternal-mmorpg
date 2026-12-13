using Eternal.Server.Persistence;
using Eternal.Shared;

namespace Eternal.Server;

// Authoritative server-side stats validator, boundary clamper, and derived stats builder (ADR-003).
internal static class StatsValidator
{
    public static CharacterStatsRecord CreateDefaultRecord(Guid characterId, DateTime utcNow)
    {
        var starter = CharacterClassCatalog.VillagerStarterStats;
        var derived = StatCalculator.Compute(CharacterClassCatalog.VillagerId, StatCalculator.MinLevel, starter);
        return new CharacterStatsRecord(
            characterId,
            CharacterClassCatalog.VillagerId,
            StatCalculator.MinLevel,
            0,
            starter.Str,
            starter.Agi,
            starter.Vit,
            starter.Int,
            starter.Dex,
            starter.Luk,
            derived.MaxHp,
            derived.MaxSp,
            utcNow);
    }

    public static CharacterStatsSnapshot ValidateAndBuild(
        CharacterStatsRecord raw,
        DateTime utcNow,
        out CharacterStatsRecord sanitizedRecord,
        out bool wasSanitized)
    {
        string classId = CharacterClassCatalog.IsValid(raw.ClassId) ? raw.ClassId : CharacterClassCatalog.VillagerId;
        int level = StatCalculator.Clamp(raw.Level, StatCalculator.MinLevel, StatCalculator.MaxLevel);
        long exp = raw.Exp < 0 ? 0 : raw.Exp;

        int str = StatCalculator.Clamp(raw.Str, BaseStats.MinValue, BaseStats.MaxValue);
        int agi = StatCalculator.Clamp(raw.Agi, BaseStats.MinValue, BaseStats.MaxValue);
        int vit = StatCalculator.Clamp(raw.Vit, BaseStats.MinValue, BaseStats.MaxValue);
        int intel = StatCalculator.Clamp(raw.Int, BaseStats.MinValue, BaseStats.MaxValue);
        int dex = StatCalculator.Clamp(raw.Dex, BaseStats.MinValue, BaseStats.MaxValue);
        int luk = StatCalculator.Clamp(raw.Luk, BaseStats.MinValue, BaseStats.MaxValue);

        var baseStats = new BaseStats(str, agi, vit, intel, dex, luk);
        var derived = StatCalculator.Compute(classId, level, baseStats);

        int currentHp = StatCalculator.Clamp(raw.CurrentHp, 0, derived.MaxHp);
        int currentSp = StatCalculator.Clamp(raw.CurrentSp, 0, derived.MaxSp);

        wasSanitized =
            classId != raw.ClassId ||
            level != raw.Level ||
            exp != raw.Exp ||
            str != raw.Str ||
            agi != raw.Agi ||
            vit != raw.Vit ||
            intel != raw.Int ||
            dex != raw.Dex ||
            luk != raw.Luk ||
            currentHp != raw.CurrentHp ||
            currentSp != raw.CurrentSp;

        sanitizedRecord = new CharacterStatsRecord(
            raw.CharacterId,
            classId,
            level,
            exp,
            str,
            agi,
            vit,
            intel,
            dex,
            luk,
            currentHp,
            currentSp,
            wasSanitized ? utcNow : raw.UpdatedUtc);

        return new CharacterStatsSnapshot(
            raw.CharacterId.ToString("N"),
            classId,
            level,
            currentHp,
            currentSp,
            baseStats,
            derived);
    }
}
