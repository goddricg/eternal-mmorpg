using System.Globalization;
using System.Numerics;
using System.Threading.Channels;
using Eternal.Server;
using Eternal.Server.Combat;
using Eternal.Shared;

// Authoritative server-side player entity managed strictly under WorldState lock.
internal sealed class Player : ICombatActor
{
    public int EntityId { get; }
    public int CombatGeneration => 0;
    public bool IsPlayer => true;
    public Guid SessionId { get; }
    public Guid? AccountId { get; }
    public Guid? CharacterId { get; }
    public string Tag { get; }
    public CharacterStatsSnapshot? Stats { get; private set; }
    public Task PendingRewards { get; set; } = Task.CompletedTask;
    public long Exp { get; set; }
    public bool ExpSubscribed { get; set; }
    public long LastEnqueuedInventoryRevision { get; set; } = -1;

    public void SendProgress(int gain, int levels)
    {
        if (Stats == null || !ExpSubscribed) return;
        int required = Eternal.Server.Persistence.Progress.Required(Stats.Level);
        Enqueue(FormattableString.Invariant($"EXP {Stats.CharacterId} {Stats.Level} {Exp} {required} {gain} {levels}"));
    }

    public void ApplyProgress(Eternal.Server.Persistence.RewardResult result)
    {
        if (Stats == null) return;
        Exp = result.State.Exp;
        var derived = StatCalculator.Compute(Stats.ClassId, result.State.Level, Stats.Base);
        MaxHp = derived.MaxHp;
        MaxSp = derived.MaxSp;
        if (Stats.Level < result.State.Level && IsAlive)
        {
            CurrentHp = MaxHp;
            CurrentSp = MaxSp;
        }
        CurrentHp = Math.Clamp(CurrentHp, 0, MaxHp);
        CurrentSp = Math.Clamp(CurrentSp, 0, MaxSp);
        AttackPower = derived.Attack;
        DefensePower = derived.Defense;
        Stats = new CharacterStatsSnapshot(Stats.CharacterId, Stats.ClassId, result.State.Level,
            CurrentHp, CurrentSp, Stats.Base, derived);
        Enqueue(StatsProtocol.FormatStats(Stats));
        SendProgress(result.Gain, result.Levels);
    }

    public Map Map { get; private set; }
    public string MapId => Map.Id;
    public int Generation { get; private set; }
    public Vector2 Position { get; private set; }
    public Vector2 CurrentPosition => Position;
    public Vector2 Target { get; private set; }
    public bool Moving => Position != Target;
    public bool SyncEnabled { get; set; }
    public Channel<string> Outbound { get; }

    // Runtime combat state (server-authoritative)
    public int CurrentHp { get; private set; }
    public int MaxHp { get; private set; }
    public int CurrentSp { get; private set; }
    public int MaxSp { get; private set; }
    public int AttackPower { get; private set; }
    public int DefensePower { get; private set; }
    public bool IsDead => CurrentHp <= 0;
    public bool IsAlive => CurrentHp > 0;
    public int? AttackTargetEntityId { get; private set; }
    public int AttackTargetGeneration { get; private set; }
    public float AttackCooldownRemaining { get; set; }

    private readonly Action disconnectSlowPeer;
    private readonly ServerMetrics? metrics;
    private Vector2 lastSentPosition;
    private Vector2 lastSentTarget;
    private bool lastSentMoving;
    private string lastSentMapId;
    private int lastSentGeneration;

    private string lastPersistedMapId;
    public long LastPersistedSequence { get; set; }
    private Vector2 lastPersistedPosition;
    private int lastPersistedHp;
    private int lastPersistedSp;

    static Player()
    {
        foreach (Map area in Map.All.Values)
            if (!area.SafeSpawn(area.Spawn) || area.Destination != null && (!area.Contains(area.Gate) ||
                !Map.All.TryGetValue(area.Destination, out var next) || !next.SafeSpawn(area.Arrival)))
                throw new InvalidOperationException($"Invalid map {area.Id}");
    }

    public Player(
        int entityId,
        Guid sessionId,
        Action disconnectSlowPeer,
        Map? initialMap = null,
        Vector2? initialPosition = null,
        string? customTag = null,
        Guid? accountId = null,
        Guid? characterId = null,
        CharacterStatsSnapshot? initialStats = null,
        ServerMetrics? metrics = null)
    {
        EntityId = entityId;
        SessionId = sessionId;
        AccountId = accountId;
        CharacterId = characterId;
        Stats = initialStats;
        Tag = string.IsNullOrEmpty(customTag) ? WorldProtocol.FormatTag(entityId, sessionId) : customTag;
        this.disconnectSlowPeer = disconnectSlowPeer;
        this.metrics = metrics;
        Map = initialMap ?? Map.All["Map_A"];
        Position = Target = initialPosition ?? Map.Spawn;

        if (initialStats != null)
        {
            CurrentHp = initialStats.CurrentHp;
            MaxHp = initialStats.MaxHp;
            CurrentSp = initialStats.CurrentSp;
            MaxSp = initialStats.MaxSp;
            AttackPower = initialStats.Derived.Attack;
            DefensePower = initialStats.Derived.Defense;
        }
        else
        {
            var d = StatCalculator.Compute(CharacterClassCatalog.VillagerId, StatCalculator.MinLevel, CharacterClassCatalog.VillagerStarterStats);
            CurrentHp = MaxHp = d.MaxHp;
            CurrentSp = MaxSp = d.MaxSp;
            AttackPower = d.Attack;
            DefensePower = d.Defense;
        }

        lastSentPosition = Position;
        lastSentTarget = Target;
        lastSentMoving = false;
        lastSentMapId = Map.Id;
        lastSentGeneration = 0;
        lastPersistedMapId = Map.Id;
        lastPersistedPosition = Position;
        lastPersistedHp = CurrentHp;
        lastPersistedSp = CurrentSp;

        Outbound = Channel.CreateBounded<string>(new BoundedChannelOptions(512)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait
        });
    }

    public bool NeedsPersistence =>
        CharacterId.HasValue && (
            Map.Id != lastPersistedMapId ||
            Position != lastPersistedPosition ||
            CurrentHp != lastPersistedHp ||
            CurrentSp != lastPersistedSp);

    public void MarkPersisted(string mapId, Vector2 position, int? hp = null, int? sp = null)
    {
        lastPersistedMapId = mapId;
        lastPersistedPosition = position;
        if (hp.HasValue) lastPersistedHp = hp.Value;
        if (sp.HasValue) lastPersistedSp = sp.Value;
    }

    public void SetAttackTarget(int targetEntityId, int targetGeneration)
    {
        AttackTargetEntityId = targetEntityId;
        AttackTargetGeneration = targetGeneration;
    }

    public bool CancelAttack()
    {
        if (!AttackTargetEntityId.HasValue) return false;
        AttackTargetEntityId = null;
        AttackTargetGeneration = 0;
        return true;
    }

    public void StopMovement()
    {
        Target = Position;
    }

    public bool TrySetApproachTarget(Vector2 destination)
    {
        if (IsDead || !WorldProtocol.IsFinite(destination.X) || !WorldProtocol.IsFinite(destination.Y))
            return false;
        if (!Map.Contains(destination) || Map.AtGate(destination))
            return false;
        Target = destination;
        return true;
    }

    public bool TryApplyDamage(int amount, out int appliedDamage, out bool killedNow)
    {
        appliedDamage = 0;
        killedNow = false;
        if (IsDead || amount <= 0) return false;

        appliedDamage = amount;
        CurrentHp = Math.Max(0, CurrentHp - amount);
        killedNow = CurrentHp == 0;
        if (killedNow)
        {
            CancelAttack();
            StopMovement();
        }
        RebuildStatsSnapshot();
        return true;
    }

    public void ApplyRespawn(Map safeMap, Vector2 safePosition)
    {
        CurrentHp = MaxHp;
        CurrentSp = MaxSp;
        Map = safeMap;
        Position = Target = safePosition;
        Generation++;
        CancelAttack();
        AttackCooldownRemaining = 0f;
        RebuildStatsSnapshot();
    }

    private void RebuildStatsSnapshot()
    {
        if (Stats == null) return;
        Stats = new CharacterStatsSnapshot(
            Stats.CharacterId,
            Stats.ClassId,
            Stats.Level,
            CurrentHp,
            CurrentSp,
            Stats.Base,
            Stats.Derived);
    }

    public bool TrySetTarget(string request)
    {
        if (IsDead) return false;
        var args = request.Split(' ');
        if (args.Length != 5 || args[0] != "MOVE" || args[1] != Map.Id ||
            args[2] != Generation.ToString(CultureInfo.InvariantCulture) ||
            !float.TryParse(args[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ||
            !float.TryParse(args[4], NumberStyles.Float, CultureInfo.InvariantCulture, out var z) ||
            !WorldProtocol.IsFinite(x) || !WorldProtocol.IsFinite(z) ||
            !Map.Contains(new Vector2(x, z)) || !Map.Clear(Position, new Vector2(x,z)))
            return false;
        Target = new Vector2(x, z);
        return true;
    }

    public bool Advance(float elapsedSeconds, out Map? previousMap)
    {
        previousMap = null;
        if (AttackCooldownRemaining > 0f && elapsedSeconds > 0f)
            AttackCooldownRemaining = Math.Max(0f, AttackCooldownRemaining - elapsedSeconds);
        if (IsDead || elapsedSeconds <= 0f || Position == Target) return false;

        float budget = elapsedSeconds * Protocol.MoveSpeed;
        Vector2 startPos = Position;
        // Substeps prevent a tick or poll gap from skipping a gate.
        while (budget > 0f && Position != Target)
        {
            var delta = Target - Position;
            float step = Math.Min(Protocol.MaxSubstep, budget);
            var next = delta.Length() <= step ? Target : Position + Vector2.Normalize(delta) * step;
            if (!Map.Clear(Position, next)) { Target = Position; break; }
            Position = next;
            budget -= step;
            if (!Map.AtGate(Position)) continue;
            previousMap = Map;
            Position = Target = Map.Arrival;
            Map = Map.All[Map.Destination];
            Generation++;
            CancelAttack();
            return true;
        }
        return Position != startPos;
    }

    public bool HasBroadcastDelta() =>
        Position != lastSentPosition ||
        Target != lastSentTarget ||
        Moving != lastSentMoving ||
        Map.Id != lastSentMapId ||
        Generation != lastSentGeneration;

    public void MarkBroadcasted()
    {
        lastSentPosition = Position;
        lastSentTarget = Target;
        lastSentMoving = Moving;
        lastSentMapId = Map.Id;
        lastSentGeneration = Generation;
    }

    public string FormatPos() => WorldProtocol.FormatPos(Map.Id, Generation, Position.X, Position.Y);

    public string FormatSelf(long tick) =>
        WorldProtocol.FormatSelf(EntityId, Tag, Map.Id, Generation, Position.X, Position.Y, Target.X, Target.Y, Moving, tick);

    public string FormatSpawn(long tick) =>
        WorldProtocol.FormatSpawn(EntityId, Tag, Map.Id, Position.X, Position.Y, Target.X, Target.Y, Moving, tick);

    public string FormatUpdate(long tick) =>
        WorldProtocol.FormatUpdate(EntityId, Map.Id, Position.X, Position.Y, Target.X, Target.Y, Moving, tick);

    public void Enqueue(string line, bool isMonster = false)
    {
        if (!Outbound.Writer.TryWrite(line))
        {
            metrics?.RecordSlowPeerDrop();
            Outbound.Writer.TryComplete();
            disconnectSlowPeer();
            return;
        }
        metrics?.RecordOutbound(isMonster, Outbound.Reader.Count);
    }
}
