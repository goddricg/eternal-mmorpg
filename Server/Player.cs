using System.Globalization;
using System.Numerics;
using System.Threading.Channels;
using Eternal.Server;
using Eternal.Shared;

// Authoritative server-side player entity managed strictly under WorldState lock.
internal sealed class Player
{
    public int EntityId { get; }
    public Guid SessionId { get; }
    public Guid? AccountId { get; }
    public Guid? CharacterId { get; }
    public string Tag { get; }
    public CharacterStatsSnapshot? Stats { get; private set; }
    public Map Map { get; private set; }
    public int Generation { get; private set; }
    public Vector2 Position { get; private set; }
    public Vector2 Target { get; private set; }
    public bool Moving => Position != Target;
    public bool SyncEnabled { get; set; }
    public Channel<string> Outbound { get; }

    private readonly Action disconnectSlowPeer;
    private readonly ServerMetrics? metrics;
    private Vector2 lastSentPosition;
    private Vector2 lastSentTarget;
    private bool lastSentMoving;
    private string lastSentMapId;
    private int lastSentGeneration;

    private string lastPersistedMapId;
    private Vector2 lastPersistedPosition;

    static Player()
    {
        foreach (Map area in Map.All.Values)
            if (!area.SafeSpawn(area.Spawn) || !area.Contains(area.Gate) ||
                !Map.All.TryGetValue(area.Destination, out var next) || !next.SafeSpawn(area.Arrival))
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
        lastSentPosition = Position;
        lastSentTarget = Target;
        lastSentMoving = false;
        lastSentMapId = Map.Id;
        lastSentGeneration = 0;
        lastPersistedMapId = Map.Id;
        lastPersistedPosition = Position;
        Outbound = Channel.CreateBounded<string>(new BoundedChannelOptions(512)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait
        });
    }

    public bool NeedsPersistence =>
        CharacterId.HasValue && (Map.Id != lastPersistedMapId || Position != lastPersistedPosition);

    public void MarkPersisted(string mapId, Vector2 position)
    {
        lastPersistedMapId = mapId;
        lastPersistedPosition = position;
    }

    public bool TrySetTarget(string request)
    {
        var args = request.Split(' ');
        if (args.Length != 5 || args[0] != "MOVE" || args[1] != Map.Id ||
            args[2] != Generation.ToString(CultureInfo.InvariantCulture) ||
            !float.TryParse(args[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ||
            !float.TryParse(args[4], NumberStyles.Float, CultureInfo.InvariantCulture, out var z) ||
            !WorldProtocol.IsFinite(x) || !WorldProtocol.IsFinite(z) ||
            !Map.Contains(new Vector2(x, z)))
            return false;
        Target = new Vector2(x, z);
        return true;
    }

    public bool Advance(float elapsedSeconds, out Map? previousMap)
    {
        previousMap = null;
        if (elapsedSeconds <= 0f || Position == Target) return false;
        float budget = elapsedSeconds * Protocol.MoveSpeed;
        Vector2 startPos = Position;
        // Substeps prevent a tick or poll gap from skipping a gate.
        while (budget > 0f && Position != Target)
        {
            var delta = Target - Position;
            float step = Math.Min(Protocol.MaxSubstep, budget);
            Position = delta.Length() <= step ? Target : Position + Vector2.Normalize(delta) * step;
            budget -= step;
            if (!Map.AtGate(Position)) continue;
            previousMap = Map;
            Position = Target = Map.Arrival;
            Map = Map.All[Map.Destination];
            Generation++;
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
