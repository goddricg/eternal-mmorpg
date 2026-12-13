using System;
using System.Collections.Generic;
using System.Globalization;

namespace Eternal.Shared
{
    // Extensible item categories per ADR-003 & Phase 007-E (only Material items are populated in Phase 007-E).
    public enum ItemCategory
    {
        Material = 0,
        Consumable = 1,
        Weapon = 2,
        Armor = 3,
        Accessory = 4,
        QuestItem = 5
    }

    public enum ItemRarity
    {
        Common = 0,
        Uncommon = 1
    }

    // Static item definition (Layer 1 of ADR-003). Pure .NET Standard 2.1, zero Unity API.
    public sealed class ItemDefinition
    {
        public string ItemDefinitionId { get; }
        public string DisplayName { get; }
        public string Description { get; }
        public ItemCategory Category { get; }
        public bool IsStackable { get; }
        public int MaxStackSize { get; }
        public string IconReference { get; }
        public ItemRarity Rarity { get; }
        public bool IsProvisionalTestValue { get; }

        public ItemDefinition(
            string itemDefinitionId,
            string displayName,
            string description,
            ItemCategory category,
            bool isStackable,
            int maxStackSize,
            string iconReference,
            ItemRarity rarity = ItemRarity.Common,
            bool isProvisionalTestValue = true)
        {
            ItemDefinitionId = itemDefinitionId;
            DisplayName = displayName;
            Description = description;
            Category = category;
            IsStackable = isStackable;
            MaxStackSize = maxStackSize;
            IconReference = iconReference;
            Rarity = rarity;
            IsProvisionalTestValue = isProvisionalTestValue;
        }

        public bool IsValid(out string reason)
        {
            if (!MonsterDefinition.IsSafeWireToken(ItemDefinitionId)) { reason = "Invalid ItemDefinitionId"; return false; }
            if (!MonsterDefinition.IsSafeWireToken(DisplayName)) { reason = "Invalid DisplayName"; return false; }
            if (string.IsNullOrWhiteSpace(Description) || Description.Length > 160) { reason = "Invalid Description"; return false; }
            if (!Enum.IsDefined(typeof(ItemCategory), Category)) { reason = "Invalid Category"; return false; }
            if (!Enum.IsDefined(typeof(ItemRarity), Rarity)) { reason = "Invalid Rarity"; return false; }
            if (!IsStackable && MaxStackSize != 1) { reason = "Non-stackable items must have MaxStackSize == 1"; return false; }
            if (IsStackable && (MaxStackSize < 1 || MaxStackSize > 9999)) { reason = "Invalid MaxStackSize"; return false; }
            if (!MonsterDefinition.IsSafeWireToken(IconReference)) { reason = "Invalid IconReference"; return false; }
            reason = string.Empty;
            return true;
        }
    }

    // Immutable static registry of prototype items (Phase 007-E: TestMaterial_001 & TestMaterial_002 only).
    public static class ItemCatalog
    {
        public const string TestMaterial001Id = "TestMaterial_001";
        public const string TestMaterial002Id = "TestMaterial_002";

        // PROVISIONAL_TEST_VALUE: prototype test materials only (not final game economy/items).
        public static readonly ItemDefinition TestMaterial001 = new ItemDefinition(
            itemDefinitionId: TestMaterial001Id,
            displayName: "TestMaterial_001",
            description: "Rough crystal shard dropped by TestMonster_001 (provisional prototype material).",
            category: ItemCategory.Material,
            isStackable: true,
            maxStackSize: 99,
            iconReference: "procedural_shard_cyan",
            rarity: ItemRarity.Common,
            isProvisionalTestValue: true);

        public static readonly ItemDefinition TestMaterial002 = new ItemDefinition(
            itemDefinitionId: TestMaterial002Id,
            displayName: "TestMaterial_002",
            description: "Radiant core fragment dropped by TestMonster_001 (provisional prototype material).",
            category: ItemCategory.Material,
            isStackable: true,
            maxStackSize: 99,
            iconReference: "procedural_core_amber",
            rarity: ItemRarity.Uncommon,
            isProvisionalTestValue: true);

        public static readonly IReadOnlyDictionary<string, ItemDefinition> All =
            new Dictionary<string, ItemDefinition>(StringComparer.Ordinal)
            {
                [TestMaterial001Id] = TestMaterial001,
                [TestMaterial002Id] = TestMaterial002
            };

        public static bool TryGet(string itemDefinitionId, out ItemDefinition definition)
        {
            definition = null;
            return !string.IsNullOrEmpty(itemDefinitionId) && All.TryGetValue(itemDefinitionId, out definition);
        }

        public static void ValidateAll()
        {
            if (All.Count == 0)
                throw new InvalidOperationException("ItemCatalog cannot be empty.");
            foreach (var kv in All)
            {
                if (kv.Key != kv.Value.ItemDefinitionId)
                    throw new InvalidOperationException($"ItemCatalog key mismatch: {kv.Key}");
                if (!kv.Value.IsValid(out string reason))
                    throw new InvalidOperationException($"Invalid ItemDefinition {kv.Key}: {reason}");
            }
        }
    }

    // Single independent-roll loot table entry using exact integer basis points (0..10000 = 0.00%..100.00%).
    public sealed class LootEntry
    {
        public const int MinDropRateBasisPoints = 0;
        public const int MaxDropRateBasisPoints = 10000;

        public int EntryIndex { get; }
        public string ItemDefinitionId { get; }
        public int DropRateBasisPoints { get; }
        public int MinQuantity { get; }
        public int MaxQuantity { get; }
        public bool IsProvisionalTestValue { get; }

        public LootEntry(
            int entryIndex,
            string itemDefinitionId,
            int dropRateBasisPoints,
            int minQuantity,
            int maxQuantity,
            bool isProvisionalTestValue = true)
        {
            EntryIndex = entryIndex;
            ItemDefinitionId = itemDefinitionId;
            DropRateBasisPoints = dropRateBasisPoints;
            MinQuantity = minQuantity;
            MaxQuantity = maxQuantity;
            IsProvisionalTestValue = isProvisionalTestValue;
        }

        public bool IsValid(out string reason)
        {
            if (EntryIndex < 0) { reason = "EntryIndex must be >= 0"; return false; }
            if (!ItemCatalog.TryGet(ItemDefinitionId, out var item)) { reason = "Unknown ItemDefinitionId"; return false; }
            if (DropRateBasisPoints < MinDropRateBasisPoints || DropRateBasisPoints > MaxDropRateBasisPoints)
            {
                reason = "DropRateBasisPoints must be in [0, 10000]";
                return false;
            }
            if (MinQuantity < 1 || MaxQuantity < MinQuantity || MaxQuantity > item.MaxStackSize)
            {
                reason = "Invalid MinQuantity/MaxQuantity";
                return false;
            }
            reason = string.Empty;
            return true;
        }
    }

    // Static monster loot table (independent roll per entry).
    public sealed class LootTable
    {
        public string LootTableId { get; }
        public IReadOnlyList<LootEntry> Entries { get; }
        public bool IndependentRolls { get; }
        public bool IsProvisionalTestValue { get; }

        public LootTable(
            string lootTableId,
            IReadOnlyList<LootEntry> entries,
            bool independentRolls = true,
            bool isProvisionalTestValue = true)
        {
            LootTableId = lootTableId;
            Entries = entries;
            IndependentRolls = independentRolls;
            IsProvisionalTestValue = isProvisionalTestValue;
        }

        public bool IsValid(out string reason)
        {
            if (!MonsterDefinition.IsSafeWireToken(LootTableId)) { reason = "Invalid LootTableId"; return false; }
            if (Entries == null || Entries.Count == 0) { reason = "LootTable must have at least one entry"; return false; }
            if (!IndependentRolls) { reason = "Only independent-roll tables are supported in prototype"; return false; }

            var seenIndices = new HashSet<int>();
            var seenItems = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < Entries.Count; i++)
            {
                var entry = Entries[i];
                if (entry == null) { reason = "Null LootEntry"; return false; }
                if (!entry.IsValid(out string entryReason)) { reason = $"Entry[{i}]: {entryReason}"; return false; }
                if (!seenIndices.Add(entry.EntryIndex)) { reason = $"Duplicate EntryIndex {entry.EntryIndex}"; return false; }
                if (!seenItems.Add(entry.ItemDefinitionId)) { reason = $"Duplicate ItemDefinitionId {entry.ItemDefinitionId}"; return false; }
            }
            reason = string.Empty;
            return true;
        }
    }

    // Immutable static registry of prototype loot tables (SAN-approved 2026-12-13, PROVISIONAL_TEST_VALUE).
    public static class LootTableCatalog
    {
        public const string TestMonster001LootId = "TestMonster_001_Loot";

        public static readonly LootTable TestMonster001Loot = new LootTable(
            lootTableId: TestMonster001LootId,
            entries: new[]
            {
                // TestMaterial_001: 80% drop rate (8000 bps), Quantity 1-3 (PROVISIONAL_TEST_VALUE)
                new LootEntry(
                    entryIndex: 0,
                    itemDefinitionId: ItemCatalog.TestMaterial001Id,
                    dropRateBasisPoints: 8000,
                    minQuantity: 1,
                    maxQuantity: 3,
                    isProvisionalTestValue: true),
                // TestMaterial_002: 25% drop rate (2500 bps), Quantity 1 (PROVISIONAL_TEST_VALUE)
                new LootEntry(
                    entryIndex: 1,
                    itemDefinitionId: ItemCatalog.TestMaterial002Id,
                    dropRateBasisPoints: 2500,
                    minQuantity: 1,
                    maxQuantity: 1,
                    isProvisionalTestValue: true)
            },
            independentRolls: true,
            isProvisionalTestValue: true);

        public static readonly IReadOnlyDictionary<string, LootTable> All =
            new Dictionary<string, LootTable>(StringComparer.Ordinal)
            {
                [TestMonster001LootId] = TestMonster001Loot
            };

        public static bool TryGet(string lootTableId, out LootTable table)
        {
            table = null;
            return !string.IsNullOrEmpty(lootTableId) && All.TryGetValue(lootTableId, out table);
        }

        public static void ValidateAll()
        {
            ItemCatalog.ValidateAll();
            if (All.Count == 0)
                throw new InvalidOperationException("LootTableCatalog cannot be empty.");
            foreach (var kv in All)
            {
                if (kv.Key != kv.Value.LootTableId)
                    throw new InvalidOperationException($"LootTableCatalog key mismatch: {kv.Key}");
                if (!kv.Value.IsValid(out string reason))
                    throw new InvalidOperationException($"Invalid LootTable {kv.Key}: {reason}");
            }
        }
    }

    public sealed class WorldLootSnapshot
    {
        public string LootId { get; }
        public string ItemDefinitionId { get; }
        public string DisplayName { get; }
        public int Quantity { get; }
        public string MapId { get; }
        public float X { get; }
        public float Z { get; }
        public string OwnerCharacterId { get; }
        public string OwnerName { get; }
        public bool IsPublic { get; }
        public int ProtectRemainingMs { get; }
        public int RemainingMs { get; }
        public long EventSeq { get; }

        public WorldLootSnapshot(
            string lootId,
            string itemDefinitionId,
            string displayName,
            int quantity,
            string mapId,
            float x,
            float z,
            string ownerCharacterId,
            string ownerName,
            bool isPublic,
            int protectRemainingMs,
            int remainingMs,
            long eventSeq)
        {
            LootId = lootId;
            ItemDefinitionId = itemDefinitionId;
            DisplayName = displayName;
            Quantity = quantity;
            MapId = mapId;
            X = x;
            Z = z;
            OwnerCharacterId = ownerCharacterId;
            OwnerName = ownerName;
            IsPublic = isPublic;
            ProtectRemainingMs = protectRemainingMs;
            RemainingMs = remainingMs;
            EventSeq = eventSeq;
        }
    }

    public sealed class WorldLootPublicNotice
    {
        public string LootId { get; }
        public string MapId { get; }
        public int RemainingMs { get; }
        public long EventSeq { get; }

        public WorldLootPublicNotice(string lootId, string mapId, int remainingMs, long eventSeq)
        {
            LootId = lootId;
            MapId = mapId;
            RemainingMs = remainingMs;
            EventSeq = eventSeq;
        }
    }

    public sealed class WorldLootDespawnNotice
    {
        public string LootId { get; }
        public string MapId { get; }
        public string Reason { get; }
        public long EventSeq { get; }

        public WorldLootDespawnNotice(string lootId, string mapId, string reason, long eventSeq)
        {
            LootId = lootId;
            MapId = mapId;
            Reason = reason;
            EventSeq = eventSeq;
        }
    }

    // Typed ground-loot network message contracts over existing TCP v1 line protocol (<= 256 ASCII bytes).
    // SAN-approved 2026-12-14 rules: visible to ALL players on the same map; 30s owner protection (highest damage owner),
    // 31-45s public pickup eligibility, 45s total ground lifetime before EXPIRED despawn.
    // No client loot creation or inventory pickup commands are allowed until Phase 007-F.
    public static class LootProtocol
    {
        public const int DefaultProtectionSeconds = 30;
        public const int DefaultProtectionMs = DefaultProtectionSeconds * 1000;
        public const int DefaultLifetimeSeconds = 45;
        public const int DefaultLifetimeMs = DefaultLifetimeSeconds * 1000;

        public const string SpawnPrefix = "LSPAWN";
        public const string PublicPrefix = "LPUBLIC";
        public const string DespawnPrefix = "LDESPAWN";
        public const string ReasonExpired = "EXPIRED";
        public const string ReasonClaimed = "CLAIMED";

        private static readonly string[] ForbiddenClientVerbs =
        {
            "LSPAWN", "LPUBLIC", "LDESPAWN",
            "SPAWN_LOOT", "DESPAWN_LOOT", "ROLL_LOOT", "CREATE_LOOT",
            "CLAIM_LOOT", "TAKE_LOOT",
            "PICKUP_LOOT", "LOOT_PICKUP",
            "GRANT_ITEM", "ADD_ITEM", "CREATE_ITEM", "GIVE_ITEM", "SPAWN_ITEM"
        };

        public static bool IsForbiddenClientLootCommand(string message)
        {
            if (string.IsNullOrEmpty(message)) return false;
            int space = message.IndexOf(' ');
            string verb = space < 0 ? message : message.Substring(0, space);
            if (verb.StartsWith("LOOT_", StringComparison.Ordinal) ||
                verb.StartsWith("ITEM_", StringComparison.Ordinal))
                return true;
            for (int i = 0; i < ForbiddenClientVerbs.Length; i++)
                if (string.Equals(verb, ForbiddenClientVerbs[i], StringComparison.Ordinal))
                    return true;
            return false;
        }

        public static string FormatSpawn(
            Guid lootId,
            string itemDefinitionId,
            string displayName,
            int quantity,
            string mapId,
            float x,
            float z,
            Guid ownerCharacterId,
            string ownerName,
            bool isPublic,
            int protectRemainingMs,
            int remainingMs,
            long eventSeq)
        {
            string safeOwner = MonsterDefinition.IsSafeWireToken(ownerName) ? ownerName : "Unknown";
            return FormattableString.Invariant(
                $"{SpawnPrefix} {lootId:N} {itemDefinitionId} {displayName} {quantity} {mapId} {x:F4} {z:F4} {ownerCharacterId:N} {safeOwner} {(isPublic ? 1 : 0)} {Math.Max(0, protectRemainingMs)} {Math.Max(0, remainingMs)} {eventSeq}");
        }

        public static string FormatPublic(Guid lootId, string mapId, int remainingMs, long eventSeq) =>
            FormattableString.Invariant(
                $"{PublicPrefix} {lootId:N} {mapId} {Math.Max(0, remainingMs)} {eventSeq}");

        public static string FormatDespawn(Guid lootId, string mapId, string reason, long eventSeq) =>
            FormattableString.Invariant(
                $"{DespawnPrefix} {lootId:N} {mapId} {reason} {eventSeq}");

        public static bool TryParseSpawn(string line, out WorldLootSnapshot snapshot)
        {
            snapshot = null;
            var p = line.Split(' ');
            if (p.Length != 14 || p[0] != SpawnPrefix) return false;
            if (!Guid.TryParseExact(p[1], "N", out _) ||
                !ItemCatalog.TryGet(p[2], out var def) ||
                !MonsterDefinition.IsSafeWireToken(p[3]) ||
                !TryPositiveInt(p[4], out int qty) || qty > def.MaxStackSize ||
                !Map.All.ContainsKey(p[5]) ||
                !TryFinite(p[6], out float x) ||
                !TryFinite(p[7], out float z) ||
                !Guid.TryParseExact(p[8], "N", out _) ||
                !MonsterDefinition.IsSafeWireToken(p[9]) ||
                !TryBit(p[10], out bool isPublic) ||
                !TryNonNegInt(p[11], out int protectRemainingMs) ||
                !TryNonNegInt(p[12], out int remainingMs) ||
                !TryPositiveLong(p[13], out long seq))
                return false;

            snapshot = new WorldLootSnapshot(p[1], p[2], p[3], qty, p[5], x, z, p[8], p[9], isPublic, protectRemainingMs, remainingMs, seq);
            return true;
        }

        public static bool TryParsePublic(string line, out WorldLootPublicNotice notice)
        {
            notice = null;
            var p = line.Split(' ');
            if (p.Length != 5 || p[0] != PublicPrefix) return false;
            if (!Guid.TryParseExact(p[1], "N", out _) ||
                !Map.All.ContainsKey(p[2]) ||
                !TryNonNegInt(p[3], out int remainingMs) ||
                !TryPositiveLong(p[4], out long seq))
                return false;

            notice = new WorldLootPublicNotice(p[1], p[2], remainingMs, seq);
            return true;
        }

        public static bool TryParseDespawn(string line, out WorldLootDespawnNotice notice)
        {
            notice = null;
            var p = line.Split(' ');
            if (p.Length != 5 || p[0] != DespawnPrefix) return false;
            if (!Guid.TryParseExact(p[1], "N", out _) ||
                !Map.All.ContainsKey(p[2]) ||
                !MonsterDefinition.IsSafeWireToken(p[3]) ||
                !TryPositiveLong(p[4], out long seq))
                return false;

            notice = new WorldLootDespawnNotice(p[1], p[2], p[3], seq);
            return true;
        }

        private static bool TryBit(string s, out bool v)
        {
            if (s == "1") { v = true; return true; }
            if (s == "0") { v = false; return true; }
            v = false;
            return false;
        }

        private static bool TryPositiveInt(string s, out int v) =>
            int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out v) && v > 0;

        private static bool TryNonNegInt(string s, out int v) =>
            int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out v) && v >= 0;

        private static bool TryPositiveLong(string s, out long v) =>
            long.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out v) && v > 0;

        private static bool TryFinite(string s, out float v) =>
            float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && WorldProtocol.IsFinite(v);
    }
}
