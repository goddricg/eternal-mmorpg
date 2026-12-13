using System.Numerics;
using Eternal.Server.Combat;
using Eternal.Shared;

namespace Eternal.Server.Monsters;

// Authoritative server-side runtime monster entity (Layer 3 of ADR-003).
internal sealed class MonsterInstance : ICombatActor
{
    private const float MaxTickStepSeconds = 0.25f;
    private const float ArrivalEpsilon = 0.05f;
    private const float WanderLeashTolerance = 0.05f;

    public int EntityId { get; }
    public int CombatGeneration => SpawnGeneration;
    public bool IsPlayer => false;
    public MonsterDefinition Definition { get; }
    public MonsterSpawnConfig SpawnConfig { get; }
    public Map Map { get; }
    public string MapId => Map.Id;
    public Vector2 SpawnPosition { get; }
    public Vector2 CurrentPosition { get; private set; }
    public Vector2 MovementTarget { get; private set; }
    // Lifetime is exactly one spawn. Dictionary order preserves first hit for rounding ties.
    public Dictionary<Guid, (Guid Account, int Damage)> Contributions { get; } = new();
    public int CurrentHp { get; private set; }
    public int MaxHp => Definition.MaxHp;
    public int AttackPower => Definition.Attack;
    public int DefensePower => Definition.Defense;
    public bool IsDead => AiState == MonsterAiState.Dead || CurrentHp <= 0;
    public bool IsAlive => !IsDead;
    public MonsterAiState AiState { get; private set; }
    public int SpawnGeneration { get; }
    public float StateTimerSeconds { get; private set; }
    public int? TargetPlayerEntityId { get; private set; }
    public float AttackCooldownRemaining { get; set; }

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

    public bool IsOutsideCombatLeash =>
        Vector2.Distance(CurrentPosition, SpawnPosition) > Definition.CombatLeashRadius;

    public void EnterIdle(float durationSeconds)
    {
        if (IsDead) return;
        TargetPlayerEntityId = null;
        AiState = MonsterAiState.Idle;
        MovementTarget = CurrentPosition;
        StateTimerSeconds = Math.Max(0.05f, durationSeconds);
    }

    public bool TryEnterWander(Vector2 target)
    {
        if (IsDead || !IsValidWalkPoint(target)) return false;
        if (Vector2.Distance(target, SpawnPosition) > SpawnConfig.WanderRadius) return false;
        TargetPlayerEntityId = null;
        AiState = MonsterAiState.Wander;
        MovementTarget = target;
        StateTimerSeconds = 0f;
        return true;
    }

    public void EnterReturn()
    {
        if (IsDead) return;
        TargetPlayerEntityId = null;
        AiState = MonsterAiState.Return;
        MovementTarget = SpawnPosition;
        StateTimerSeconds = 0f;
    }

    // Configuration-driven retaliation hook (PassiveRetaliatory reacts when damaged; deterministic first-locked target policy).
    public void OnDamagedBy(int attackerPlayerEntityId)
    {
        if (IsDead) return;
        if (Definition.BehaviorType != MonsterBehaviorType.PassiveRetaliatory)
            return;
        if (!TargetPlayerEntityId.HasValue)
        {
            TargetPlayerEntityId = attackerPlayerEntityId;
            if (AiState != MonsterAiState.Attack)
                AiState = MonsterAiState.Chase;
            StateTimerSeconds = 0f;
        }
    }

    public void ClearCombatTargetIfMatching(int playerEntityId)
    {
        if (IsDead) return;
        if (TargetPlayerEntityId == playerEntityId)
            EnterReturn();
    }

    public bool TryApplyDamage(int amount, out int appliedDamage, out bool killedNow)
    {
        appliedDamage = 0;
        killedNow = false;
        if (IsDead || amount <= 0) return false;

        appliedDamage = Math.Min(CurrentHp, amount);
        CurrentHp = Math.Max(0, CurrentHp - amount);
        if (CurrentHp == 0)
        {
            AiState = MonsterAiState.Dead;
            TargetPlayerEntityId = null;
            MovementTarget = CurrentPosition;
            AttackCooldownRemaining = 0f;
            killedNow = true;
        }
        return true;
    }

    // Admin/test harness hook (stdin only) to displace a monster safely inside map bounds for RETURN AI testing.
    public bool TryAdminDisplace(Vector2 destination)
    {
        if (IsDead || !IsValidWalkPoint(destination)) return false;
        CurrentPosition = destination;
        MovementTarget = destination;
        return true;
    }

    public void StepAi(
        float elapsedSeconds,
        Func<MonsterInstance, Vector2?> pickWanderTarget,
        Func<float> nextIdleSeconds,
        Func<int, string, (bool Valid, Vector2 Position)>? resolveTargetPlayer = null,
        Action<MonsterInstance, int>? onMonsterAttackReady = null)
    {
        if (IsDead || !WorldProtocol.IsFinite(elapsedSeconds) || elapsedSeconds <= 0f) return;
        float dt = Math.Min(elapsedSeconds, MaxTickStepSeconds);

        if (AttackCooldownRemaining > 0f)
            AttackCooldownRemaining = Math.Max(0f, AttackCooldownRemaining - dt);

        bool inCombatState = AiState == MonsterAiState.Chase || AiState == MonsterAiState.Attack;

        // Peaceful states enforce WanderRadius leash; combat states enforce CombatLeashRadius.
        if (!inCombatState && AiState != MonsterAiState.Return && IsOutsideWanderRadius)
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
                if (!AdvanceTowardTarget(dt, enforceWanderRadius: true, allowGateDetour: false))
                {
                    EnterIdle(nextIdleSeconds());
                }
                else if (Vector2.Distance(CurrentPosition, MovementTarget) <= ArrivalEpsilon)
                {
                    EnterIdle(nextIdleSeconds());
                }
                break;

            case MonsterAiState.Return:
                MovementTarget = SpawnPosition;
                AdvanceTowardTarget(dt, enforceWanderRadius: false, allowGateDetour: true);
                float returnTolerance = Math.Max(0.15f, SpawnConfig.SpawnRadius * 0.5f);
                if (Vector2.Distance(CurrentPosition, SpawnPosition) <= returnTolerance)
                    EnterIdle(nextIdleSeconds());
                break;

            case MonsterAiState.Chase:
            case MonsterAiState.Attack:
                if (!TargetPlayerEntityId.HasValue || resolveTargetPlayer == null)
                {
                    EnterReturn();
                    break;
                }
                int targetId = TargetPlayerEntityId.Value;
                var targetInfo = resolveTargetPlayer(targetId, Map.Id);
                if (!targetInfo.Valid ||
                    IsOutsideCombatLeash ||
                    Vector2.Distance(targetInfo.Position, SpawnPosition) > Definition.CombatLeashRadius + 0.5f)
                {
                    EnterReturn();
                    break;
                }

                float distToPlayer = Vector2.Distance(CurrentPosition, targetInfo.Position);
                if (distToPlayer <= Definition.AttackRange)
                {
                    AiState = MonsterAiState.Attack;
                    MovementTarget = CurrentPosition;
                    if (AttackCooldownRemaining <= 0f)
                        onMonsterAttackReady?.Invoke(this, targetId);
                }
                else
                {
                    AiState = MonsterAiState.Chase;
                    Vector2 desiredGoal = ComputeSafeChasePoint(targetInfo.Position);
                    MovementTarget = desiredGoal;
                    AdvanceTowardTarget(dt, enforceWanderRadius: false, allowGateDetour: true);
                    if (Vector2.Distance(CurrentPosition, targetInfo.Position) <= Definition.AttackRange)
                    {
                        AiState = MonsterAiState.Attack;
                        MovementTarget = CurrentPosition;
                        if (AttackCooldownRemaining <= 0f)
                            onMonsterAttackReady?.Invoke(this, targetId);
                    }
                }
                break;
        }
    }

    private Vector2 ComputeSafeChasePoint(Vector2 playerPos)
    {
        Vector2 delta = playerPos - CurrentPosition;
        float dist = delta.Length();
        float stopDist = Math.Min(Definition.AttackRange * 0.78f, Math.Max(0.5f, dist));
        if (dist <= stopDist + 0.05f) return CurrentPosition;
        Vector2 candidate = playerPos - (delta / dist) * stopDist;
        return IsValidWalkPoint(candidate) ? candidate : (IsValidWalkPoint(playerPos) ? playerPos : CurrentPosition);
    }

    private bool AdvanceTowardTarget(float dt, bool enforceWanderRadius, bool allowGateDetour)
    {
        if (!IsValidCoordinate(MovementTarget)) return false;
        float budget = dt * Definition.MoveSpeed;
        if (!WorldProtocol.IsFinite(budget) || budget <= 0f) return false;

        while (budget > 1e-5f)
        {
            Vector2 delta = MovementTarget - CurrentPosition;
            float dist = delta.Length();
            if (dist <= 1e-5f)
                return true;

            float step = Math.Min(Protocol.MaxSubstep, Math.Min(budget, dist));
            Vector2 candidate = dist <= step
                ? MovementTarget
                : CurrentPosition + (delta / dist) * step;

            bool candidateOk = IsValidWalkPoint(candidate) &&
                (!enforceWanderRadius || Vector2.Distance(candidate, SpawnPosition) <= SpawnConfig.WanderRadius + WanderLeashTolerance);

            if (!candidateOk && allowGateDetour)
            {
                if (!TryFindGateDetourCandidate(step, out candidate))
                    return false;
                candidateOk = true;
            }

            if (!candidateOk)
                return false;

            CurrentPosition = candidate;
            budget -= step;
        }

        return true;
    }

    // Navigates smoothly around the circular map gate while preserving exact per-tick step <= movement budget.
    private bool TryFindGateDetourCandidate(float step, out Vector2 bestCandidate)
    {
        bestCandidate = CurrentPosition;
        Vector2 toGate = CurrentPosition - Map.Gate;
        Vector2 radial = toGate.LengthSquared() > 1e-6f ? Vector2.Normalize(toGate) : Vector2.UnitY;
        Vector2 tangentPos = new Vector2(-radial.Y, radial.X);
        Vector2 tangentNeg = new Vector2(radial.Y, -radial.X);

        Vector2[] dirs =
        {
            Vector2.Normalize(tangentPos + radial * 0.15f),
            Vector2.Normalize(tangentNeg + radial * 0.15f),
            tangentPos,
            tangentNeg,
            Vector2.Normalize(tangentPos + radial * 0.55f),
            Vector2.Normalize(tangentNeg + radial * 0.55f),
            radial
        };

        float bestScore = float.MaxValue;
        bool found = false;
        for (int i = 0; i < dirs.Length; i++)
        {
            Vector2 candidate = CurrentPosition + dirs[i] * step;
            if (!IsValidWalkPoint(candidate)) continue;
            float score = Vector2.Distance(candidate, MovementTarget) + i * 0.002f;
            if (score < bestScore)
            {
                bestScore = score;
                bestCandidate = candidate;
                found = true;
            }
        }
        return found;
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
