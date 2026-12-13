using System.Diagnostics;
using Eternal.Shared;

namespace Eternal.Server.Combat;

internal sealed class CombatOptions
{
    public float PlayerAttackIntervalSeconds { get; init; } = CombatConstants.PlayerAttackIntervalSeconds;
    public float MonsterAttackIntervalSeconds { get; init; } = 1.0f;
}

// Unique combat outcome event record preparing cleanly for Phase 007-D (EXP) & Phase 007-E (Loot).
internal sealed record CombatOutcome(
    long OutcomeId,
    int DeadEntityId,
    int DeadGeneration,
    bool DeadIsPlayer,
    int KillerEntityId,
    string MapId,
    long Tick);

internal readonly struct CombatBroadcast
{
    public string MapId { get; }
    public string WireLine { get; }
    public bool IsMonster { get; }

    public CombatBroadcast(string mapId, string wireLine, bool isMonster)
    {
        MapId = mapId;
        WireLine = wireLine;
        IsMonster = isMonster;
    }
}

// Server-authoritative damage, death, and outcome resolution engine (always called under WorldState lock).
internal sealed class CombatEngine
{
    private readonly CombatOptions options;
    private readonly ServerMetrics metrics;
    private readonly Action<string> log;
    private long nextEventId;
    private long nextOutcomeId;

    public CombatEngine(CombatOptions options, ServerMetrics metrics, Action<string> log)
    {
        this.options = options;
        this.metrics = metrics;
        this.log = log;
    }

    public float PlayerAttackIntervalSeconds => options.PlayerAttackIntervalSeconds;
    public float MonsterAttackIntervalSeconds => options.MonsterAttackIntervalSeconds;

    public long AllocateEventId() => ++nextEventId;

    public bool TryResolveMeleeHit(
        ICombatActor attacker,
        ICombatActor target,
        long tick,
        List<CombatBroadcast> broadcasts,
        out int appliedDamage,
        out bool killedNow,
        out CombatOutcome? outcome)
    {
        long startTs = Stopwatch.GetTimestamp();
        appliedDamage = 0;
        killedNow = false;
        outcome = null;

        if (!attacker.IsAlive || !target.IsAlive || attacker.MapId != target.MapId)
            return false;

        int damage = CombatCalculator.ComputeMeleeDamage(attacker.AttackPower, target.DefensePower);
        if (!target.TryApplyDamage(damage, out appliedDamage, out killedNow))
            return false;

        long dmgEventId = ++nextEventId;
        string dmgLine = CombatProtocol.FormatDamage(
            dmgEventId,
            attacker.EntityId,
            target.EntityId,
            target.CombatGeneration,
            appliedDamage,
            target.CurrentHp,
            target.MaxHp,
            target.MapId,
            tick);
        broadcasts.Add(new CombatBroadcast(target.MapId, dmgLine, isMonster: !target.IsPlayer));
        metrics.RecordCombatEvent();

        if (target.IsPlayer)
        {
            string hpLine = CombatProtocol.FormatHp(
                target.EntityId,
                target.CombatGeneration,
                target.CurrentHp,
                target.MaxHp,
                target.IsDead,
                target.MapId,
                tick);
            broadcasts.Add(new CombatBroadcast(target.MapId, hpLine, isMonster: false));
        }

        if (killedNow)
        {
            long deathEventId = ++nextEventId;
            long outcomeId = ++nextOutcomeId;
            outcome = new CombatOutcome(
                outcomeId,
                target.EntityId,
                target.CombatGeneration,
                target.IsPlayer,
                attacker.EntityId,
                target.MapId,
                tick);

            string deathLine = CombatProtocol.FormatDeath(
                deathEventId,
                outcomeId,
                target.EntityId,
                target.CombatGeneration,
                attacker.EntityId,
                target.MapId,
                tick);
            broadcasts.Add(new CombatBroadcast(target.MapId, deathLine, isMonster: !target.IsPlayer));
            metrics.RecordCombatEvent();
            log($"COMBAT_OUTCOME outcome={outcomeId} dead={target.EntityId} gen={target.CombatGeneration} isPlayer={(target.IsPlayer ? 1 : 0)} killer={attacker.EntityId} map={target.MapId} tick={tick}");
        }

        double elapsedMs = (Stopwatch.GetTimestamp() - startTs) * 1000d / Stopwatch.Frequency;
        metrics.RecordAttackProcessing(elapsedMs);
        return true;
    }
}
