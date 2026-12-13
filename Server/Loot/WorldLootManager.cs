using Eternal.Server.Persistence;
using Eternal.Shared;

namespace Eternal.Server.Loot;

internal enum LootPickupEligibility
{
    Allowed = 0,
    NotFound = 1,
    Expired = 2,
    WrongMap = 3,
    OwnerProtected = 4
}

internal sealed class WorldLootInstance
{
    public WorldLootRecord Record { get; }
    public string DisplayName { get; }
    public bool IsPublicUnlocked { get; set; }
    public long LastEventSeq { get; set; }

    public WorldLootInstance(WorldLootRecord record, string displayName, long initialEventSeq)
    {
        Record = record;
        DisplayName = displayName;
        IsPublicUnlocked = record.IsPublic;
        LastEventSeq = initialEventSeq;
    }

    public int RemainingProtectMs(DateTime utcNow)
    {
        if (IsPublicUnlocked) return 0;
        DateTime now = utcNow.Kind == DateTimeKind.Utc ? utcNow : utcNow.ToUniversalTime();
        double ms = (Record.ProtectedUntilUtc - now).TotalMilliseconds;
        return ms <= 0d ? 0 : (int)Math.Ceiling(ms);
    }

    public int RemainingMs(DateTime utcNow)
    {
        DateTime now = utcNow.Kind == DateTimeKind.Utc ? utcNow : utcNow.ToUniversalTime();
        double ms = (Record.ExpiresUtc - now).TotalMilliseconds;
        return ms <= 0d ? 0 : (int)Math.Ceiling(ms);
    }
}

// Runtime ground-loot lifecycle manager owned strictly under WorldState lock.
// Enforces SAN-approved 2026-12-14 rules:
// - Map-scoped public visibility (everyone on same map sees all active ground loot)
// - First 30s owner-only pickup eligibility (highest effective damage; tie-break first hit)
// - Remaining 31-45s public pickup eligibility for all players on the map
// - 45s total ground lifetime before EXPIRED despawn
internal sealed class WorldLootManager
{
    private readonly Dictionary<Guid, WorldLootInstance> activeById = new();
    private long eventSequence;

    public int ActiveCount => activeById.Count;

    public void Hydrate(IReadOnlyList<WorldLootRecord> records)
    {
        for (int i = 0; i < records.Count; i++)
            TryAddInternal(records[i]);
    }

    public List<WorldLootInstance> AddCommittedLoot(IReadOnlyList<WorldLootRecord> records)
    {
        var added = new List<WorldLootInstance>(records.Count);
        for (int i = 0; i < records.Count; i++)
        {
            var inst = TryAddInternal(records[i]);
            if (inst != null)
                added.Add(inst);
        }
        return added;
    }

    // Returns ALL unexpired ground loot on mapId (visible to every player in that map).
    public List<WorldLootInstance> GetVisibleOnMap(string mapId, DateTime utcNow)
    {
        DateTime now = utcNow.Kind == DateTimeKind.Utc ? utcNow : utcNow.ToUniversalTime();
        var visible = new List<WorldLootInstance>();
        foreach (var inst in activeById.Values)
        {
            if (inst.Record.MapId == mapId && inst.Record.ExpiresUtc > now)
                visible.Add(inst);
        }
        visible.Sort((a, b) =>
        {
            int cmp = DateTime.Compare(a.Record.CreatedUtc, b.Record.CreatedUtc);
            return cmp != 0 ? cmp : a.Record.EntryIndex.CompareTo(b.Record.EntryIndex);
        });
        return visible;
    }

    // Server-authoritative pickup eligibility gate (consumed by future Phase 007-F inventory pickup).
    public bool CanPickup(
        Guid lootId,
        Guid requesterCharacterId,
        string requesterMapId,
        DateTime utcNow,
        out LootPickupEligibility eligibility)
    {
        if (!activeById.TryGetValue(lootId, out var inst))
        {
            eligibility = LootPickupEligibility.NotFound;
            return false;
        }

        DateTime now = utcNow.Kind == DateTimeKind.Utc ? utcNow : utcNow.ToUniversalTime();
        if (inst.Record.ExpiresUtc <= now)
        {
            eligibility = LootPickupEligibility.Expired;
            return false;
        }

        if (!string.Equals(inst.Record.MapId, requesterMapId, StringComparison.Ordinal))
        {
            eligibility = LootPickupEligibility.WrongMap;
            return false;
        }

        bool publicNow = inst.IsPublicUnlocked || inst.Record.ProtectedUntilUtc <= now;
        if (!publicNow && inst.Record.OwnerCharacterId != requesterCharacterId)
        {
            eligibility = LootPickupEligibility.OwnerProtected;
            return false;
        }

        eligibility = LootPickupEligibility.Allowed;
        return true;
    }

    public void StepLifecycle(
        DateTime utcNow,
        out List<WorldLootInstance>? becamePublic,
        out List<WorldLootInstance>? expired)
    {
        becamePublic = null;
        expired = null;
        if (activeById.Count == 0) return;

        DateTime now = utcNow.Kind == DateTimeKind.Utc ? utcNow : utcNow.ToUniversalTime();
        foreach (var inst in activeById.Values)
        {
            if (inst.Record.ExpiresUtc <= now)
            {
                expired ??= new List<WorldLootInstance>();
                expired.Add(inst);
            }
            else if (!inst.IsPublicUnlocked && inst.Record.ProtectedUntilUtc <= now)
            {
                inst.IsPublicUnlocked = true;
                inst.LastEventSeq = ++eventSequence;
                becamePublic ??= new List<WorldLootInstance>();
                becamePublic.Add(inst);
            }
        }

        if (expired != null)
        {
            for (int i = 0; i < expired.Count; i++)
            {
                var inst = expired[i];
                activeById.Remove(inst.Record.LootId);
                inst.LastEventSeq = ++eventSequence;
            }
        }
    }

    public string FormatSpawnLine(WorldLootInstance instance, DateTime utcNow)
    {
        int remProt = instance.RemainingProtectMs(utcNow);
        bool isPub = instance.IsPublicUnlocked || remProt == 0;
        return LootProtocol.FormatSpawn(
            instance.Record.LootId,
            instance.Record.ItemDefinitionId,
            instance.DisplayName,
            instance.Record.Quantity,
            instance.Record.MapId,
            instance.Record.PosX,
            instance.Record.PosZ,
            instance.Record.OwnerCharacterId,
            instance.Record.OwnerName,
            isPub,
            isPub ? 0 : remProt,
            instance.RemainingMs(utcNow),
            instance.LastEventSeq);
    }

    public string FormatPublicLine(WorldLootInstance instance, DateTime utcNow) =>
        LootProtocol.FormatPublic(
            instance.Record.LootId,
            instance.Record.MapId,
            instance.RemainingMs(utcNow),
            instance.LastEventSeq);

    public string FormatDespawnLine(WorldLootInstance instance) =>
        LootProtocol.FormatDespawn(
            instance.Record.LootId,
            instance.Record.MapId,
            LootProtocol.ReasonExpired,
            instance.LastEventSeq);

    private WorldLootInstance? TryAddInternal(WorldLootRecord record)
    {
        if (activeById.ContainsKey(record.LootId))
            return null;
        string displayName = ItemCatalog.TryGet(record.ItemDefinitionId, out var def)
            ? def.DisplayName
            : record.ItemDefinitionId;
        var instance = new WorldLootInstance(record, displayName, ++eventSequence);
        activeById.Add(record.LootId, instance);
        return instance;
    }
}
