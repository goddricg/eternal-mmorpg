using System;
using System.Collections.Generic;
using Eternal.Server.Persistence;
using Eternal.Shared;

namespace Eternal.Server.Inventory;

internal readonly record struct InventorySlotMutation(
    bool IsInsert,
    int SlotIndex,
    string ItemDefinitionId,
    int PreviousQuantity,
    int NewQuantity,
    Guid ItemInstanceId);

internal sealed record InventoryAddPlan(
    bool Fits,
    long NewRevision,
    IReadOnlyList<InventorySlotMutation> Mutations);

// Generic server-side stack-merge and slot allocation planner (no hardcoded item IDs).
internal static class InventoryPlanner
{
    public static InventoryAddPlan PlanAdd(
        IReadOnlyList<InventorySlotRecord> currentSlots,
        int capacity,
        long currentRevision,
        ItemDefinition itemDef,
        int addQuantity,
        Func<Guid>? instanceIdFactory = null)
    {
        if (itemDef == null || !itemDef.IsValid(out _))
            throw new ArgumentException("Invalid ItemDefinition.", nameof(itemDef));
        if (capacity < InventoryConstants.MinCapacity || capacity > InventoryConstants.MaxCapacity)
            throw new ArgumentOutOfRangeException(nameof(capacity));
        if (addQuantity <= 0)
            throw new ArgumentOutOfRangeException(nameof(addQuantity));

        var factory = instanceIdFactory ?? Guid.NewGuid;
        var slotMap = new Dictionary<int, InventorySlotRecord>(currentSlots.Count);
        for (int i = 0; i < currentSlots.Count; i++)
        {
            var s = currentSlots[i];
            if (s.SlotIndex < 0 || s.SlotIndex >= capacity || s.Quantity <= 0)
                throw new PersistenceException($"Corrupted persisted inventory slot index {s.SlotIndex} for capacity {capacity}.");
            slotMap[s.SlotIndex] = s;
        }

        var mutations = new List<InventorySlotMutation>();
        int remaining = addQuantity;

        // 1. Stackable items merge into existing partial stacks (lowest SlotIndex first) before taking empty slots.
        if (itemDef.IsStackable && itemDef.MaxStackSize > 1)
        {
            for (int idx = 0; idx < capacity && remaining > 0; idx++)
            {
                if (!slotMap.TryGetValue(idx, out var existing)) continue;
                if (!string.Equals(existing.ItemDefinitionId, itemDef.ItemDefinitionId, StringComparison.Ordinal)) continue;
                if (existing.Quantity >= itemDef.MaxStackSize) continue;

                int room = itemDef.MaxStackSize - existing.Quantity;
                int add = Math.Min(remaining, room);
                remaining -= add;
                mutations.Add(new InventorySlotMutation(
                    IsInsert: false,
                    SlotIndex: idx,
                    ItemDefinitionId: itemDef.ItemDefinitionId,
                    PreviousQuantity: existing.Quantity,
                    NewQuantity: existing.Quantity + add,
                    ItemInstanceId: existing.ItemInstanceId));
            }
        }

        // 2. Allocate empty slots (lowest empty SlotIndex first). Non-stackables strictly allocate 1 per slot.
        int perSlotCap = itemDef.IsStackable ? itemDef.MaxStackSize : 1;
        for (int idx = 0; idx < capacity && remaining > 0; idx++)
        {
            if (slotMap.ContainsKey(idx)) continue;
            int add = Math.Min(remaining, perSlotCap);
            remaining -= add;
            mutations.Add(new InventorySlotMutation(
                IsInsert: true,
                SlotIndex: idx,
                ItemDefinitionId: itemDef.ItemDefinitionId,
                PreviousQuantity: 0,
                NewQuantity: add,
                ItemInstanceId: factory()));
        }

        // 3. Strict All-or-Nothing rule: if any remainder cannot fit, abort cleanly with zero mutations.
        if (remaining > 0)
            return new InventoryAddPlan(Fits: false, currentRevision, Array.Empty<InventorySlotMutation>());

        return new InventoryAddPlan(Fits: true, checked(currentRevision + 1), mutations);
    }
}
