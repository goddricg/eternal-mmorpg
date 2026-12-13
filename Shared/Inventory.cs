using System;
using System.Globalization;

namespace Eternal.Shared
{
    // PROVISIONAL_TEST_VALUE: prototype inventory & pickup rules approved by SAN (2026-12-14).
    public static class InventoryConstants
    {
        public const int DefaultCapacity = 20;
        public const int MinCapacity = 1;
        public const int MaxCapacity = 200;
        public const float PickupRange = 1.8f;
        public const float ApproachStopDistance = 1.4f;
        public const int MinRequestIdLength = 1;
        public const int MaxRequestIdLength = 32;
    }

    public sealed class InventorySlotSnapshot
    {
        public int SlotIndex { get; }
        public string ItemDefinitionId { get; }
        public int Quantity { get; }
        public string ItemInstanceId { get; }

        public InventorySlotSnapshot(int slotIndex, string itemDefinitionId, int quantity, string itemInstanceId)
        {
            SlotIndex = slotIndex;
            ItemDefinitionId = itemDefinitionId;
            Quantity = quantity;
            ItemInstanceId = itemInstanceId;
        }
    }

    public sealed class InventorySnapshotNotice
    {
        public string CharacterId { get; }
        public int Capacity { get; }
        public long Revision { get; }
        public int SlotCount { get; }

        public InventorySnapshotNotice(string characterId, int capacity, long revision, int slotCount)
        {
            CharacterId = characterId;
            Capacity = capacity;
            Revision = revision;
            SlotCount = slotCount;
        }
    }

    public sealed class InventoryDeltaNotice
    {
        public string CharacterId { get; }
        public long Revision { get; }
        public int SlotIndex { get; }
        public string ItemDefinitionId { get; }
        public int Quantity { get; }
        public string ItemInstanceId { get; }

        public InventoryDeltaNotice(
            string characterId,
            long revision,
            int slotIndex,
            string itemDefinitionId,
            int quantity,
            string itemInstanceId)
        {
            CharacterId = characterId;
            Revision = revision;
            SlotIndex = slotIndex;
            ItemDefinitionId = itemDefinitionId;
            Quantity = quantity;
            ItemInstanceId = itemInstanceId;
        }
    }

    public sealed class PickupOkNotice
    {
        public string LootId { get; }
        public string RequestId { get; }
        public string ItemDefinitionId { get; }
        public int Quantity { get; }
        public long Revision { get; }

        public PickupOkNotice(string lootId, string requestId, string itemDefinitionId, int quantity, long revision)
        {
            LootId = lootId;
            RequestId = requestId;
            ItemDefinitionId = itemDefinitionId;
            Quantity = quantity;
            Revision = revision;
        }
    }

    public sealed class PickupErrNotice
    {
        public string Code { get; }
        public string LootId { get; }
        public string RequestId { get; }

        public PickupErrNotice(string code, string lootId, string requestId)
        {
            Code = code;
            LootId = lootId;
            RequestId = requestId;
        }
    }

    // Typed TCP v1 contracts for private Character Inventory & atomic ground pickup (<= 256 ASCII bytes per line).
    public static class InventoryProtocol
    {
        public const string PickupVerb = "PICKUP";
        public const string GetInventoryVerb = "GET_INVENTORY";

        public const string InventoryBeginPrefix = "INVENTORY_BEGIN";
        public const string InventoryItemPrefix = "INVENTORY_ITEM";
        public const string InventoryEndPrefix = "INVENTORY_END";
        public const string InventoryDeltaPrefix = "INVENTORY_DELTA";
        public const string PickupOkPrefix = "PICKUP_OK";
        public const string PickupErrPrefix = "PICKUP_ERR";

        public const string ErrNotFound = "NOT_FOUND";
        public const string ErrExpired = "EXPIRED";
        public const string ErrOwnerProtected = "OWNER_PROTECTED";
        public const string ErrWrongMap = "WRONG_MAP";
        public const string ErrOutOfRange = "OUT_OF_RANGE";
        public const string ErrDead = "DEAD";
        public const string ErrInvFull = "INV_FULL";
        public const string ErrAlreadyClaimed = "ALREADY_CLAIMED";
        public const string ErrUnauthorized = "UNAUTHORIZED";
        public const string ErrInvalid = "INVALID";
        public const string ErrStorage = "STORAGE";

        public const string EmptyLootToken = "0";
        public const string EmptyReqToken = "-";

        private static readonly string[] ForbiddenClientVerbs =
        {
            "INVENTORY_BEGIN", "INVENTORY_ITEM", "INVENTORY_END", "INVENTORY_DELTA",
            "PICKUP_OK", "PICKUP_ERR",
            "SET_INVENTORY", "INVENTORY_SET", "INVENTORY_ADD", "INVENTORY_DEL", "INVENTORY_CLEAR",
            "CLEAR_INVENTORY", "ADD_ITEM", "SET_QUANTITY", "GRANT_ITEM", "CREATE_ITEM",
            "GIVE_ITEM", "SPAWN_ITEM", "REMOVE_ITEM", "DELETE_ITEM", "DROP_ITEM"
        };

        public static bool IsForbiddenClientInventoryMutation(string message)
        {
            if (string.IsNullOrEmpty(message)) return false;
            int space = message.IndexOf(' ');
            string verb = space < 0 ? message : message.Substring(0, space);
            if (verb.StartsWith("INVENTORY_", StringComparison.Ordinal))
                return true;
            for (int i = 0; i < ForbiddenClientVerbs.Length; i++)
                if (string.Equals(verb, ForbiddenClientVerbs[i], StringComparison.Ordinal))
                    return true;
            return false;
        }

        public static bool IsValidRequestId(string token)
        {
            if (string.IsNullOrEmpty(token) ||
                token.Length < InventoryConstants.MinRequestIdLength ||
                token.Length > InventoryConstants.MaxRequestIdLength)
                return false;
            for (int i = 0; i < token.Length; i++)
            {
                char c = token[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
                          (c >= '0' && c <= '9') || c == '_' || c == '-';
                if (!ok) return false;
            }
            return true;
        }

        public static string FormatPickup(Guid lootId, string requestId) =>
            FormattableString.Invariant($"{PickupVerb} {lootId:N} {requestId}");

        public static string FormatPickup(string lootIdHex, string requestId) =>
            FormattableString.Invariant($"{PickupVerb} {lootIdHex} {requestId}");

        public static bool TryParsePickup(string line, out Guid lootId, out string requestId)
        {
            lootId = Guid.Empty;
            requestId = string.Empty;
            var p = line.Split(' ');
            if (p.Length != 3 || p[0] != PickupVerb) return false;
            if (!Guid.TryParseExact(p[1], "N", out lootId) || lootId == Guid.Empty) return false;
            if (!IsValidRequestId(p[2])) return false;
            requestId = p[2];
            return true;
        }

        public static string FormatInventoryBegin(Guid characterId, int capacity, long revision, int slotCount) =>
            FormattableString.Invariant($"{InventoryBeginPrefix} {characterId:N} {capacity} {revision} {slotCount}");

        public static string FormatInventoryItem(int slotIndex, string itemDefinitionId, int quantity, Guid instanceId) =>
            FormattableString.Invariant($"{InventoryItemPrefix} {slotIndex} {itemDefinitionId} {quantity} {instanceId:N}");

        public static string FormatInventoryEnd(Guid characterId, long revision) =>
            FormattableString.Invariant($"{InventoryEndPrefix} {characterId:N} {revision}");

        public static string FormatInventoryDelta(
            Guid characterId,
            long revision,
            int slotIndex,
            string itemDefinitionId,
            int quantity,
            Guid instanceId) =>
            FormattableString.Invariant($"{InventoryDeltaPrefix} {characterId:N} {revision} {slotIndex} {itemDefinitionId} {quantity} {instanceId:N}");

        public static string FormatPickupOk(Guid lootId, string requestId, string itemDefinitionId, int quantity, long revision) =>
            FormattableString.Invariant($"{PickupOkPrefix} {lootId:N} {requestId} {itemDefinitionId} {quantity} {revision}");

        public static string FormatPickupErr(string code, Guid? lootId = null, string requestId = null)
        {
            string lid = lootId.HasValue && lootId.Value != Guid.Empty ? lootId.Value.ToString("N") : EmptyLootToken;
            string req = !string.IsNullOrEmpty(requestId) && MonsterDefinition.IsSafeWireToken(requestId)
                ? requestId
                : EmptyReqToken;
            return $"{PickupErrPrefix} {code} {lid} {req}";
        }

        public static bool TryParseInventoryBegin(string line, out InventorySnapshotNotice notice)
        {
            notice = null;
            var p = line.Split(' ');
            if (p.Length != 5 || p[0] != InventoryBeginPrefix) return false;
            if (!Guid.TryParseExact(p[1], "N", out _) ||
                !TryIntRange(p[2], InventoryConstants.MinCapacity, InventoryConstants.MaxCapacity, out int cap) ||
                !TryNonNegLong(p[3], out long rev) ||
                !TryIntRange(p[4], 0, cap, out int count))
                return false;
            notice = new InventorySnapshotNotice(p[1], cap, rev, count);
            return true;
        }

        public static bool TryParseInventoryItem(string line, out InventorySlotSnapshot slot)
        {
            slot = null;
            var p = line.Split(' ');
            if (p.Length != 5 || p[0] != InventoryItemPrefix) return false;
            if (!TryIntRange(p[1], 0, InventoryConstants.MaxCapacity - 1, out int idx) ||
                !ItemCatalog.TryGet(p[2], out var def) ||
                !TryIntRange(p[3], 1, def.MaxStackSize, out int qty) ||
                !Guid.TryParseExact(p[4], "N", out var inst) || inst == Guid.Empty)
                return false;
            slot = new InventorySlotSnapshot(idx, p[2], qty, p[4]);
            return true;
        }

        public static bool TryParseInventoryEnd(string line, out string characterId, out long revision)
        {
            characterId = string.Empty;
            revision = 0;
            var p = line.Split(' ');
            if (p.Length != 3 || p[0] != InventoryEndPrefix) return false;
            if (!Guid.TryParseExact(p[1], "N", out _) || !TryNonNegLong(p[2], out revision))
                return false;
            characterId = p[1];
            return true;
        }

        public static bool TryParseInventoryDelta(string line, out InventoryDeltaNotice notice)
        {
            notice = null;
            var p = line.Split(' ');
            if (p.Length != 7 || p[0] != InventoryDeltaPrefix) return false;
            if (!Guid.TryParseExact(p[1], "N", out _) ||
                !TryNonNegLong(p[2], out long rev) ||
                !TryIntRange(p[3], 0, InventoryConstants.MaxCapacity - 1, out int idx) ||
                !TryIntRange(p[5], 0, 9999, out int qty))
                return false;

            if (qty == 0)
            {
                if (!MonsterDefinition.IsSafeWireToken(p[4]) || !Guid.TryParseExact(p[6], "N", out _))
                    return false;
                notice = new InventoryDeltaNotice(p[1], rev, idx, p[4], 0, p[6]);
                return true;
            }

            if (!ItemCatalog.TryGet(p[4], out var def) || qty > def.MaxStackSize ||
                !Guid.TryParseExact(p[6], "N", out var inst) || inst == Guid.Empty)
                return false;

            notice = new InventoryDeltaNotice(p[1], rev, idx, p[4], qty, p[6]);
            return true;
        }

        public static bool TryParsePickupOk(string line, out PickupOkNotice notice)
        {
            notice = null;
            var p = line.Split(' ');
            if (p.Length != 6 || p[0] != PickupOkPrefix) return false;
            if (!Guid.TryParseExact(p[1], "N", out _) ||
                !IsValidRequestId(p[2]) ||
                !ItemCatalog.TryGet(p[3], out var def) ||
                !TryIntRange(p[4], 1, def.MaxStackSize, out int qty) ||
                !TryNonNegLong(p[5], out long rev))
                return false;
            notice = new PickupOkNotice(p[1], p[2], p[3], qty, rev);
            return true;
        }

        public static bool TryParsePickupErr(string line, out PickupErrNotice notice)
        {
            notice = null;
            var p = line.Split(' ');
            if (p.Length != 4 || p[0] != PickupErrPrefix) return false;
            if (!MonsterDefinition.IsSafeWireToken(p[1]) ||
                !MonsterDefinition.IsSafeWireToken(p[2]) ||
                !MonsterDefinition.IsSafeWireToken(p[3]))
                return false;
            notice = new PickupErrNotice(p[1], p[2], p[3]);
            return true;
        }

        private static bool TryIntRange(string s, int min, int max, out int value) =>
            int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= min && value <= max;

        private static bool TryNonNegLong(string s, out long value) =>
            long.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= 0;
    }
}
