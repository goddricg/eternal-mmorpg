using System.Numerics;
using Eternal.Shared;

namespace Eternal.Server.Monsters;

// Authoritative server-side runtime monster entity (Layer 3 of ADR-003).
internal sealed class MonsterInstance
{
    private const float MaxTickStepSeconds = 0.25f;
    private const float ArrivalEpsilon = 0.05f;
    private const float WanderLeashTolerance = 0.05f;

    public int EntityId { get; }
    public MonsterDefinition Definition { get; }
    public MonsterSpawnConfig SpawnConfig { get; }
    public Map Map { get; }
    public Vector2 SpawnPosition { get; }
    public Vector2 CurrentPosition { get; private set; }
    public Vector2 MovementTarget { get; private set; }
    public int CurrentHp { get; }
    public MonsterAiState AiState { get; private set; }
    public int SpawnGeneration { get; }
    public float StateTimerSeconds { get; private set; }

    private Vector2 lastSentPosition;
    private Vector2 lastSentTarget;
    private MonsterAiState lastSentAiState;
    private int lastSentHp;

    public MonsterInstance(
        int entityId,
        MonsterDefinition definition,
        MonsterSpawnConfig spawnConfig,
        Map map,
        Vector2 spawnPosition,
        int spawnGeneration,
        float initialIdleSeconds)
    {
        if (!MonsterProtocol.IsMonsterEntityId(entityId))
            throw new ArgumentOutOfRangeException(nameof(entityId), "Monster EntityId must exceed EntityIdBase.");
        if (!WorldProtocol.IsFinite(spawnPosition.X) || !WorldProtocol.IsFinite(spawnPosition.Y) || !map.SafeSpawn(spawnPosition))
            throw new ArgumentException("Spawn position must be finite and inside a safe map region.", nameof(spawnPosition));

        EntityId = entityId;
        Definition = definition;
        SpawnConfig = spawnConfig;
        Map = map;
        SpawnPosition = spawnPosition;
        CurrentPosition = spawnPosition;
        MovementTarget = spawnPosition;
        CurrentHp = definition.MaxHp;
        AiState = MonsterAiState.Idle;
        SpawnGeneration = spawnGeneration;
        StateTimerSeconds = Math.Max(0.05f, initialIdleSeconds);

        lastSentPosition = CurrentPosition;
        lastSentTarget = MovementTarget;
        lastSentAiState = AiState;
        lastSentHp = CurrentHp;
    }

    public bool IsOutsideWanderRadius =>
        Vector2.Distance(CurrentPosition, SpawnPosition) > SpawnConfig.WanderRadius + WanderLeashTolerance;

    public void EnterIdle(float durationSeconds)
    {
        AiState = MonsterAiState.Idle;
        MovementTarget = CurrentPosition;
        StateTimerSeconds = Math.Max(0.05f, durationSeconds);
    }

    public bool TryEnterWander(Vector2 target)
    {
        if (!IsValidWalkPoint(target)) return false;
        if (Vector2.Distance(target, SpawnPosition) > SpawnConfig.WanderRadius) return false;
        AiState = MonsterAiState.Wander;
        MovementTarget = target;
        StateTimerSeconds = 0f;
        return true;
    }

    public void EnterReturn()
    {
        AiState = MonsterAiState.Return;
        MovementTarget = SpawnPosition;
        StateTimerSeconds = 0f;
    }

    // Admin/test harness hook (stdin only) to displace a monster safely inside map bounds for RETURN AI testing.
    public bool TryAdminDisplace(Vector2 destination)
    {
        if (!IsValidWalkPoint(destination)) return false;
        CurrentPosition = destination;
        MovementTarget = destination;
        return true;
    }

    public void StepAi(float elapsedSeconds, Func<MonsterInstance, Vector2?> pickWanderTarget, Func<float> nextIdleSeconds)
    {
        if (!WorldProtocol.IsFinite(elapsedSeconds) || elapsedSeconds <= 0f) return;
        float dt = Math.Min(elapsedSeconds, MaxTickStepSeconds);

        // Enforce wander radius leash: any displacement beyond WanderRadius triggers RETURN immediately.
        if (AiState != MonsterAiState.Return && IsOutsideWanderRadius)
        {
            EnterReturn();
        }

        switch (AiState)
        {
            case MonsterAiState.Idle:
                StateTimerSeconds -= dt;
                if (StateTimerSeconds <= 0f)
                {
                    Vector2? target = pickWanderTarget(this);
                    if (target.HasValue && TryEnterWander(target.Value))
                        return;
                    EnterIdle(nextIdleSeconds());
                }
                break;

            case MonsterAiState.Wander:
                if (!AdvanceTowardTarget(dt, enforceWanderRadius: true))
                {
                    EnterIdle(nextIdleSeconds());
                }
                else if (Vector2.Distance(CurrentPosition, MovementTarget) <= ArrivalEpsilon)
                {
                    CurrentPosition = MovementTarget;
                    EnterIdle(nextIdleSeconds());
                }
                break;

            case MonsterAiState.Return:
                MovementTarget = SpawnPosition;
                if (!AdvanceTowardTarget(dt, enforceWanderRadius: false))
                {
                    // Fallback: stay inside valid map and snap only if genuinely wedged against gate.
                    if (Map.SafeSpawn(SpawnPosition))
                        CurrentPosition = SpawnPosition;
                    EnterIdle(nextIdleSeconds());
                }
                else
                {
                    float returnTolerance = Math.Max(0.15f, SpawnConfig.SpawnRadius * 0.5f);
                    if (Vector2.Distance(CurrentPosition, SpawnPosition) <= returnTolerance)
                        EnterIdle(nextIdleSeconds());
                }
                break;
        }
    }

    private bool AdvanceTowardTarget(float dt, bool enforceWanderRadius)
    {
        if (!IsValidCoordinate(MovementTarget)) return false;
        float budget = dt * Definition.MoveSpeed;
        if (!WorldProtocol.IsFinite(budget) || budget <= 0f) return false;

        while (budget > 0f)
        {
            Vector2 delta = MovementTarget - CurrentPosition;
            float dist = delta.Length();
            if (dist <= ArrivalEpsilon)
            {
                if (IsValidWalkPoint(MovementTarget) &&
                    (!enforceWanderRadius || Vector2.Distance(MovementTarget, SpawnPosition) <= SpawnConfig.WanderRadius + WanderLeashTolerance))
                {
                    CurrentPosition = MovementTarget;
                    return true;
                }
                return false;
            }

            float step = Math.Min(Protocol.MaxSubstep, Math.Min(budget, dist));
            Vector2 candidate = CurrentPosition + (delta / dist) * step;
            if (!IsValidWalkPoint(candidate))
                return false;
            if (enforceWanderRadius && Vector2.Distance(candidate, SpawnPosition) > SpawnConfig.WanderRadius + WanderLeashTolerance)
                return false;

            CurrentPosition = candidate;
            budget -= step;
        }

        return true;
    }

    public bool IsValidWalkPoint(Vector2 point) =>
        IsValidCoordinate(point) && Map.Contains(point) && !Map.AtGate(point);

    private static bool IsValidCoordinate(Vector2 p) =>
        WorldProtocol.IsFinite(p.X) && WorldProtocol.IsFinite(p.Y);

    public bool HasBroadcastDelta() =>
        CurrentPosition != lastSentPosition ||
        MovementTarget != lastSentTarget ||
        AiState != lastSentAiState ||
        CurrentHp != lastSentHp;

    public void MarkBroadcasted()
    {
        lastSentPosition = CurrentPosition;
        lastSentTarget = MovementTarget;
        lastSentAiState = AiState;
        lastSentHp = CurrentHp;
    }

    public string FormatSpawn(long tick) =>
        MonsterProtocol.FormatSpawn(
            EntityId,
            Definition.MonsterDefinitionId,
            Definition.DisplayName,
            Map.Id,
            CurrentPosition.X,
            CurrentPosition.Y,
            MovementTarget.X,
            MovementTarget.Y,
            CurrentHp,
            Definition.MaxHp,
            AiState,
            SpawnGeneration,
            tick);

    public string FormatUpdate(long tick) =>
        MonsterProtocol.FormatUpdate(
            EntityId,
            Map.Id,
            CurrentPosition.X,
            CurrentPosition.Y,
            MovementTarget.X,
            MovementTarget.Y,
            CurrentHp,
            Definition.MaxHp,
            AiState,
            SpawnGeneration,
            tick);

    public string FormatDespawn(string reason, long tick) =>
        MonsterProtocol.FormatDespawn(EntityId, Map.Id, reason, SpawnGeneration, tick);
}
