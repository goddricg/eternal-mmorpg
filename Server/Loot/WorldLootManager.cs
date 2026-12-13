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
    public int PendingClaims { get; set; }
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
// Coordinates live map visibility, 30s/45s transitions, in-flight claim locks, and claimed/expired history.
internal sealed class WorldLootManager
{
    private const int RecentHistoryCap = 1024;

    private readonly Dictionary<Guid, WorldLootInstance> activeById = new();
    private readonly Dictionary<(Guid LootId, Guid CharId, string RequestId), (string ItemId, int Qty, long Revision)> recentClaims = new();
    private readonly Queue<(Guid LootId, Guid CharId, string RequestId)> recentClaimOrder = new();
    private readonly HashSet<Guid> recentlyClaimedIds = new();
    private readonly HashSet<Guid> recentlyExpiredIds = new();
    private readonly Queue<Guid> recentIdOrder = new();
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

    public bool TryGetActive(Guid lootId, out WorldLootInstance? instance) =>
        activeById.TryGetValue(lootId, out instance);

    public bool TryGetRecentClaim(Guid lootId, Guid charId, string requestId, out (string ItemId, int Qty, long Revision) receipt) =>
        recentClaims.TryGetValue((lootId, charId, requestId), out receipt);

    public bool WasRecentlyClaimed(Guid lootId) => recentlyClaimedIds.Contains(lootId);
    public bool WasRecentlyExpired(Guid lootId) => recentlyExpiredIds.Contains(lootId);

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

    public string? MarkClaimedAndRemove(Guid lootId, Guid claimerCharId, string requestId, string itemDefId, int qty, long revision)
    {
        if (!activeById.Remove(lootId, out var inst))
            return null;

        inst.PendingClaims = 0;
        inst.LastEventSeq = ++eventSequence;
        RecordRecentId(lootId, claimed: true);
        RecordRecentClaimReceipt(lootId, claimerCharId, requestId, itemDefId, qty, revision);
        return LootProtocol.FormatDespawn(inst.Record.LootId, inst.Record.MapId, LootProtocol.ReasonClaimed, inst.LastEventSeq);
    }

    public string? MarkExpiredIfActive(Guid lootId)
    {
        if (!activeById.Remove(lootId, out var inst))
            return null;

        inst.PendingClaims = 0;
        inst.LastEventSeq = ++eventSequence;
        RecordRecentId(lootId, claimed: false);
        return LootProtocol.FormatDespawn(inst.Record.LootId, inst.Record.MapId, LootProtocol.ReasonExpired, inst.LastEventSeq);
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
            // Defer removal while an atomic DB claim transaction is in flight so CLAIMED vs EXPIRED stay strictly consistent.
            if (inst.PendingClaims > 0)
                continue;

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
                RecordRecentId(inst.Record.LootId, claimed: false);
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

    private void RecordRecentId(Guid lootId, bool claimed)
    {
        if (claimed)
        {
            recentlyExpiredIds.Remove(lootId);
            recentlyClaimedIds.Add(lootId);
        }
        else
        {
            recentlyClaimedIds.Remove(lootId);
            recentlyExpiredIds.Add(lootId);
        }
        recentIdOrder.Enqueue(lootId);
        while (recentIdOrder.Count > RecentHistoryCap)
        {
            var old = recentIdOrder.Dequeue();
            recentlyClaimedIds.Remove(old);
            recentlyExpiredIds.Remove(old);
        }
    }

    private void RecordRecentClaimReceipt(Guid lootId, Guid charId, string requestId, string itemDefId, int qty, long revision)
    {
        var key = (lootId, charId, requestId);
        recentClaims[key] = (itemDefId, qty, revision);
        recentClaimOrder.Enqueue(key);
        while (recentClaimOrder.Count > RecentHistoryCap)
            recentClaims.Remove(recentClaimOrder.Dequeue());
    }
}
