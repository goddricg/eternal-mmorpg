using Eternal.Server.Persistence;
using Eternal.Shared;

namespace Eternal.Server.Loot;

internal sealed class WorldLootInstance
{
    public WorldLootRecord Record { get; }
    public string DisplayName { get; }
    public long LastEventSeq { get; set; }

    public WorldLootInstance(WorldLootRecord record, string displayName, long initialEventSeq)
    {
        Record = record;
        DisplayName = displayName;
        LastEventSeq = initialEventSeq;
    }

    public int RemainingMs(DateTime utcNow)
    {
        DateTime now = utcNow.Kind == DateTimeKind.Utc ? utcNow : utcNow.ToUniversalTime();
        double ms = (Record.ExpiresUtc - now).TotalMilliseconds;
        return ms <= 0d ? 0 : (int)Math.Ceiling(ms);
    }
}

// Runtime ground-loot lifecycle manager owned strictly under WorldState lock.
// Guarantees owner-only visibility, map isolation, duplicate suppression, and non-blocking expiration.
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

    public List<WorldLootInstance> GetVisibleForOwnerOnMap(Guid ownerCharacterId, string mapId, DateTime utcNow)
    {
        DateTime now = utcNow.Kind == DateTimeKind.Utc ? utcNow : utcNow.ToUniversalTime();
        var visible = new List<WorldLootInstance>();
        foreach (var inst in activeById.Values)
        {
            if (inst.Record.OwnerCharacterId == ownerCharacterId &&
                inst.Record.MapId == mapId &&
                inst.Record.ExpiresUtc > now)
            {
                visible.Add(inst);
            }
        }
        visible.Sort((a, b) =>
        {
            int cmp = DateTime.Compare(a.Record.CreatedUtc, b.Record.CreatedUtc);
            return cmp != 0 ? cmp : a.Record.EntryIndex.CompareTo(b.Record.EntryIndex);
        });
        return visible;
    }

    public List<WorldLootInstance>? ExpireElapsed(DateTime utcNow)
    {
        if (activeById.Count == 0) return null;
        DateTime now = utcNow.Kind == DateTimeKind.Utc ? utcNow : utcNow.ToUniversalTime();
        List<WorldLootInstance>? expired = null;
        foreach (var inst in activeById.Values)
        {
            if (inst.Record.ExpiresUtc <= now)
            {
                expired ??= new List<WorldLootInstance>();
                expired.Add(inst);
            }
        }
        if (expired == null) return null;
        for (int i = 0; i < expired.Count; i++)
        {
            var inst = expired[i];
            activeById.Remove(inst.Record.LootId);
            inst.LastEventSeq = ++eventSequence;
        }
        return expired;
    }

    public string FormatSpawnLine(WorldLootInstance instance, DateTime utcNow) =>
        LootProtocol.FormatSpawn(
            instance.Record.LootId,
            instance.Record.ItemDefinitionId,
            instance.DisplayName,
            instance.Record.Quantity,
            instance.Record.MapId,
            instance.Record.PosX,
            instance.Record.PosZ,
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
