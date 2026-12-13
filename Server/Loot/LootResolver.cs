using System.Diagnostics;
using System.Numerics;
using System.Security.Cryptography;
using Eternal.Server.Persistence;
using Eternal.Shared;

namespace Eternal.Server.Loot;

internal sealed class LootOptions
{
    // Null in production (uses cryptographic RNG); set via --loot-seed only for deterministic tests.
    public int? Seed { get; set; }
    // SAN-approved 2026-12-14 rules: 45s total ground lifetime, first 30s owner-only protection,
    // remaining 31-45s (15s) open to all players in the same map; overridable for fast QA.
    public int ProtectionMs { get; set; } = LootProtocol.DefaultProtectionMs;
    public int LifetimeMs { get; set; } = LootProtocol.DefaultLifetimeMs;
}

internal readonly record struct RolledLootDrop(int EntryIndex, string ItemDefinitionId, int Quantity);

// Server-authoritative loot ownership & independent-roll drop resolver.
// Never accepts probabilities, RNG seeds, or drop results from clients.
internal sealed class LootResolver
{
    private readonly object rngLock = new();
    private readonly Random? deterministicRng;
    private readonly int protectionMs;
    private readonly int lifetimeMs;

    public int ProtectionMs => protectionMs;
    public int LifetimeMs => lifetimeMs;
    public bool IsDeterministicSeeded => deterministicRng != null;

    public LootResolver(LootOptions? options = null)
    {
        LootTableCatalog.ValidateAll();
        var opts = options ?? new LootOptions();
        if (opts.LifetimeMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(options), "Loot lifetime must be positive.");
        if (opts.ProtectionMs < 0 || opts.ProtectionMs > opts.LifetimeMs)
            throw new ArgumentOutOfRangeException(nameof(options), "Loot protection window must be in [0, LifetimeMs].");
        protectionMs = opts.ProtectionMs;
        lifetimeMs = opts.LifetimeMs;
        if (opts.Seed.HasValue)
            deterministicRng = new Random(opts.Seed.Value);
    }

    // Ownership rule (SAN approved):
    // Highest total Effective Damage against this monster spawn; tie-break by first-hit insertion order.
    public static (Guid AccountId, Guid CharacterId) SelectLootOwner(IReadOnlyList<DamageCredit> credits)
    {
        if (credits == null || credits.Count == 0)
            throw new ArgumentException("At least one valid damage contributor is required.", nameof(credits));

        int bestIndex = -1;
        int bestDamage = -1;
        for (int i = 0; i < credits.Count; i++)
        {
            var c = credits[i];
            if (c.Damage <= 0 || c.Account == Guid.Empty || c.Character == Guid.Empty)
                throw new ArgumentException("Invalid damage contribution record.", nameof(credits));
            // Strict '>' preserves earliest index (first-hit) on exact effective damage ties.
            if (c.Damage > bestDamage)
            {
                bestDamage = c.Damage;
                bestIndex = i;
            }
        }

        return (credits[bestIndex].Account, credits[bestIndex].Character);
    }

    // Evaluates each entry independently using exact basis points (0..10000).
    // 0 bps NEVER drops; 10000 bps ALWAYS drops.
    public IReadOnlyList<RolledLootDrop> RollEntries(LootTable table)
    {
        if (table == null)
            throw new ArgumentNullException(nameof(table));
        if (!table.IsValid(out string reason))
            throw new ArgumentException($"Invalid loot table: {table.LootTableId} ({reason})", nameof(table));

        var drops = new List<RolledLootDrop>(table.Entries.Count);
        for (int i = 0; i < table.Entries.Count; i++)
        {
            var entry = table.Entries[i];
            if (entry.DropRateBasisPoints <= 0)
                continue;

            bool dropped = entry.DropRateBasisPoints >= LootEntry.MaxDropRateBasisPoints ||
                           NextInt(0, LootEntry.MaxDropRateBasisPoints) < entry.DropRateBasisPoints;
            if (!dropped)
                continue;

            int qty = entry.MinQuantity == entry.MaxQuantity
                ? entry.MinQuantity
                : NextInt(entry.MinQuantity, entry.MaxQuantity + 1);
            drops.Add(new RolledLootDrop(entry.EntryIndex, entry.ItemDefinitionId, qty));
        }
        return drops;
    }

    // Resolves a single immutable LootRollPlan (pre-assigned LootIds, protection deadline & total expiration)
    // so persistence retries never re-roll or alter timers.
    public LootRollPlan CreateRollPlan(
        LootTable table,
        IReadOnlyList<DamageCredit> credits,
        string ownerNameFallback,
        Map map,
        Vector2 monsterPosition,
        DateTime utcNow,
        out double resolutionMs)
    {
        long startTs = Stopwatch.GetTimestamp();
        DateTime createdUtc = utcNow.Kind == DateTimeKind.Utc ? utcNow : utcNow.ToUniversalTime();
        DateTime protectedUntilUtc = createdUtc.AddMilliseconds(protectionMs);
        DateTime expiresUtc = createdUtc.AddMilliseconds(lifetimeMs);

        var (ownerAccountId, ownerCharacterId) = SelectLootOwner(credits);
        Vector2 safeOrigin = ClampSafePoint(map, monsterPosition, map.Spawn);
        var rolled = RollEntries(table);
        var items = new List<LootRollItem>(rolled.Count);

        for (int i = 0; i < rolled.Count; i++)
        {
            Vector2 dropPos = ComputeDropPosition(map, safeOrigin, i, rolled.Count);
            items.Add(new LootRollItem(
                Guid.NewGuid(),
                rolled[i].EntryIndex,
                rolled[i].ItemDefinitionId,
                rolled[i].Quantity,
                dropPos.X,
                dropPos.Y));
        }

        string ownerName = MonsterDefinition.IsSafeWireToken(ownerNameFallback) ? ownerNameFallback : "Traveler";
        resolutionMs = Stopwatch.GetElapsedTime(startTs).TotalMilliseconds;
        return new LootRollPlan(
            ownerAccountId,
            ownerCharacterId,
            ownerName,
            map.Id,
            safeOrigin.X,
            safeOrigin.Y,
            createdUtc,
            protectedUntilUtc,
            expiresUtc,
            items);
    }

    private int NextInt(int minInclusive, int maxExclusive)
    {
        if (deterministicRng != null)
        {
            lock (rngLock)
                return deterministicRng.Next(minInclusive, maxExclusive);
        }
        return RandomNumberGenerator.GetInt32(minInclusive, maxExclusive);
    }

    private static Vector2 ComputeDropPosition(Map map, Vector2 origin, int index, int totalCount)
    {
        if (totalCount <= 1)
            return origin;

        float angle = (MathF.PI * 2f * index) / totalCount + 0.45f;
        const float radius = 0.34f;
        Vector2 candidate = origin + new Vector2(MathF.Cos(angle) * radius, MathF.Sin(angle) * radius);
        return ClampSafePoint(map, candidate, origin);
    }

    private static Vector2 ClampSafePoint(Map map, Vector2 candidate, Vector2 fallback)
    {
        if (WorldProtocol.IsFinite(candidate.X) && WorldProtocol.IsFinite(candidate.Y))
        {
            float margin = 0.35f;
            var clamped = new Vector2(
                Math.Clamp(candidate.X, -(map.Limits.X - margin), map.Limits.X - margin),
                Math.Clamp(candidate.Y, -(map.Limits.Y - margin), map.Limits.Y - margin));
            if (map.SafeSpawn(clamped))
                return clamped;
        }
        return map.SafeSpawn(fallback) ? fallback : map.Spawn;
    }
}
