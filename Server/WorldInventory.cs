using System.Diagnostics;
using System.Numerics;
using Eternal.Server.Loot;
using Eternal.Server.Persistence;
using Eternal.Shared;

internal sealed partial class WorldState
{
    // Serialize competing claims per loot ID so concurrent public racers deterministically settle through SQLite.
    private readonly Dictionary<Guid, Task> pendingByLoot = new();

    public void SendInventorySnapshotToPlayerLocked(Player target, CharacterInventorySnapshot snapshot)
    {
        if (!target.CharacterId.HasValue || target.CharacterId.Value != snapshot.CharacterId)
            return;

        target.Enqueue(InventoryProtocol.FormatInventoryBegin(
            snapshot.CharacterId,
            snapshot.Capacity,
            snapshot.Revision,
            snapshot.Slots.Count));
        for (int i = 0; i < snapshot.Slots.Count; i++)
        {
            var slot = snapshot.Slots[i];
            target.Enqueue(InventoryProtocol.FormatInventoryItem(
                slot.SlotIndex,
                slot.ItemDefinitionId,
                slot.Quantity,
                slot.ItemInstanceId));
        }
        target.Enqueue(InventoryProtocol.FormatInventoryEnd(snapshot.CharacterId, snapshot.Revision));
    }

    public void HandleGetInventory(Guid sessionId)
    {
        if (rewardStore == null) return;

        Guid charId;
        lock (gate)
        {
            if (!bySession.TryGetValue(sessionId, out var player) || !player.CharacterId.HasValue)
                return;
            charId = player.CharacterId.Value;
        }

        int depth = Interlocked.Increment(ref rewardDepth);
        if (depth > 512)
        {
            Interlocked.Decrement(ref rewardDepth);
            lock (gate)
                if (bySession.TryGetValue(sessionId, out var p))
                    p.Enqueue(InventoryProtocol.FormatPickupErr(InventoryProtocol.ErrStorage));
            return;
        }

        Task previous;
        lock (gate)
            previous = pendingByCharacter.GetValueOrDefault(charId, Task.CompletedTask);

        Task? job = null;
        job = Task.Run(async () =>
        {
            try
            {
                await previous;
                var snapshot = rewardStore.LoadCharacterInventory(charId);
                lock (gate)
                {
                    if (bySession.TryGetValue(sessionId, out var p) && p.SyncEnabled && p.CharacterId == charId)
                        SendInventorySnapshotToPlayerLocked(p, snapshot);
                }
            }
            catch (PersistenceException ex)
            {
                log($"INV_LOAD_FAILED char={charId:N} error={ex.Message}");
                lock (gate)
                    if (bySession.TryGetValue(sessionId, out var p))
                        p.Enqueue(InventoryProtocol.FormatPickupErr(InventoryProtocol.ErrStorage));
            }
            finally
            {
                lock (gate)
                {
                    if (pendingByCharacter.GetValueOrDefault(charId) == job)
                        pendingByCharacter.Remove(charId);
                }
                Interlocked.Decrement(ref rewardDepth);
            }
        });

        lock (gate)
        {
            pendingByCharacter[charId] = job;
            if (bySession.TryGetValue(sessionId, out var p) && p.CharacterId == charId)
                p.PendingRewards = job;
        }
    }

    public bool HandlePickupLoot(Guid sessionId, string request)
    {
        long procStart = Stopwatch.GetTimestamp();
        List<CharacterPersistenceSnapshot>? persistAfterLock;
        bool dispatched = false;

        lock (gate)
        {
            persistAfterLock = StepAllLocked();
            if (!bySession.TryGetValue(sessionId, out var player) ||
                !player.AccountId.HasValue || !player.CharacterId.HasValue)
                goto Done;

            if (!InventoryProtocol.TryParsePickup(request, out Guid lootId, out string requestId))
            {
                player.Enqueue(InventoryProtocol.FormatPickupErr(InventoryProtocol.ErrInvalid));
                goto Done;
            }

            if (player.IsDead)
            {
                player.Enqueue(InventoryProtocol.FormatPickupErr(InventoryProtocol.ErrDead, lootId, requestId));
                goto Done;
            }

            if (!WorldProtocol.IsFinite(player.Position.X) || !WorldProtocol.IsFinite(player.Position.Y))
            {
                player.Enqueue(InventoryProtocol.FormatPickupErr(InventoryProtocol.ErrInvalid, lootId, requestId));
                goto Done;
            }

            Guid accountId = player.AccountId.Value;
            Guid charId = player.CharacterId.Value;
            string mapId = player.Map.Id;

            if (worldLoot.TryGetActive(lootId, out var inst) && inst != null)
            {
                if (!string.Equals(inst.Record.MapId, mapId, StringComparison.Ordinal))
                {
                    player.Enqueue(InventoryProtocol.FormatPickupErr(InventoryProtocol.ErrWrongMap, lootId, requestId));
                    goto Done;
                }

                float dist = Vector2.Distance(player.Position, new Vector2(inst.Record.PosX, inst.Record.PosZ));
                if (dist > InventoryConstants.PickupRange + 0.002f)
                {
                    player.Enqueue(InventoryProtocol.FormatPickupErr(InventoryProtocol.ErrOutOfRange, lootId, requestId));
                    goto Done;
                }

                if (!worldLoot.CanPickup(lootId, charId, mapId, DateTime.UtcNow, out var elig))
                {
                    string code = elig switch
                    {
                        LootPickupEligibility.Expired => InventoryProtocol.ErrExpired,
                        LootPickupEligibility.WrongMap => InventoryProtocol.ErrWrongMap,
                        LootPickupEligibility.OwnerProtected => InventoryProtocol.ErrOwnerProtected,
                        _ => InventoryProtocol.ErrNotFound
                    };
                    player.Enqueue(InventoryProtocol.FormatPickupErr(code, lootId, requestId));
                    goto Done;
                }
            }
            else
            {
                if (worldLoot.TryGetRecentClaim(lootId, charId, requestId, out var cached))
                {
                    player.Enqueue(InventoryProtocol.FormatPickupOk(lootId, requestId, cached.ItemId, cached.Qty, cached.Revision));
                    dispatched = true;
                    goto Done;
                }
                if (worldLoot.WasRecentlyClaimed(lootId))
                {
                    player.Enqueue(InventoryProtocol.FormatPickupErr(InventoryProtocol.ErrAlreadyClaimed, lootId, requestId));
                    goto Done;
                }
                if (worldLoot.WasRecentlyExpired(lootId))
                {
                    player.Enqueue(InventoryProtocol.FormatPickupErr(InventoryProtocol.ErrExpired, lootId, requestId));
                    goto Done;
                }
                // If store is available, allow DB authoritative check (e.g. post-restart idempotent retry or unknown ID -> NOT_FOUND).
                if (rewardStore == null)
                {
                    player.Enqueue(InventoryProtocol.FormatPickupErr(InventoryProtocol.ErrNotFound, lootId, requestId));
                    goto Done;
                }
            }

            if (rewardStore == null)
            {
                player.Enqueue(InventoryProtocol.FormatPickupErr(InventoryProtocol.ErrStorage, lootId, requestId));
                goto Done;
            }

            int depth = Interlocked.Increment(ref rewardDepth);
            if (depth > 512)
            {
                Interlocked.Decrement(ref rewardDepth);
                player.Enqueue(InventoryProtocol.FormatPickupErr(InventoryProtocol.ErrStorage, lootId, requestId));
                log($"PICKUP_FAILED char={charId:N} loot={lootId:N} queue_full");
                goto Done;
            }

            if (inst != null)
                inst.PendingClaims++;

            Task prevChar = pendingByCharacter.GetValueOrDefault(charId, Task.CompletedTask);
            Task prevLoot = pendingByLoot.GetValueOrDefault(lootId, Task.CompletedTask);
            Task prevLoad = loading.GetValueOrDefault(charId)?.Task ?? Task.CompletedTask;
            Task combinedPrev = Task.WhenAll(prevChar, prevLoot, prevLoad);

            long queued = Stopwatch.GetTimestamp();
            Task? job = null;
            job = Task.Run(async () =>
            {
                try
                {
                    await combinedPrev;
                    LootClaimResult claim;
                    long txStart = Stopwatch.GetTimestamp();
                    try
                    {
                        claim = rewardStore.CommitLootClaim(lootId, requestId, accountId, charId, mapId, DateTime.UtcNow);
                    }
                    finally
                    {
                        metrics.RecordInventoryTransaction(Stopwatch.GetElapsedTime(txStart).TotalMilliseconds, depth);
                    }

                    lock (gate)
                    {
                        if (worldLoot.TryGetActive(lootId, out var activeInst) && activeInst != null && activeInst.PendingClaims > 0)
                            activeInst.PendingClaims--;

                        Player? sessionNow = bySession.TryGetValue(sessionId, out var s) && s.CharacterId == charId ? s : null;
                        Player? onlineOwner = bySession.Values.FirstOrDefault(p => p.SyncEnabled && p.CharacterId == charId);

                        switch (claim.Status)
                        {
                            case LootClaimStatus.Ok:
                                string? despawnLine = worldLoot.MarkClaimedAndRemove(
                                    lootId, charId, requestId, claim.ItemDefinitionId, claim.GrantedQuantity, claim.ResultingRevision);
                                if (!string.IsNullOrEmpty(despawnLine))
                                    BroadcastMapLineLocked(claim.MapId, despawnLine, isMonster: false, excludedPeerIds: null);

                                Player? notifyTarget = sessionNow ?? onlineOwner;
                                if (notifyTarget != null && notifyTarget.SyncEnabled)
                                {
                                    for (int i = 0; i < claim.Mutations.Count; i++)
                                    {
                                        var m = claim.Mutations[i];
                                        notifyTarget.Enqueue(InventoryProtocol.FormatInventoryDelta(
                                            charId, claim.ResultingRevision, m.SlotIndex,
                                            m.ItemDefinitionId, m.NewQuantity, m.ItemInstanceId));
                                    }
                                    notifyTarget.Enqueue(InventoryProtocol.FormatPickupOk(
                                        lootId, requestId, claim.ItemDefinitionId, claim.GrantedQuantity, claim.ResultingRevision));
                                }
                                log($"PICKUP_OK char={charId:N} loot={lootId:N} req={requestId} item={claim.ItemDefinitionId} qty={claim.GrantedQuantity} rev={claim.ResultingRevision} dup={claim.IsDuplicateReplay} total_ms={Stopwatch.GetElapsedTime(queued).TotalMilliseconds:F4}");
                                break;

                            case LootClaimStatus.Expired:
                                string? expLine = worldLoot.MarkExpiredIfActive(lootId);
                                if (!string.IsNullOrEmpty(expLine))
                                    BroadcastMapLineLocked(claim.MapId, expLine, isMonster: false, excludedPeerIds: null);
                                if (sessionNow != null && sessionNow.SyncEnabled)
                                    sessionNow.Enqueue(InventoryProtocol.FormatPickupErr(InventoryProtocol.ErrExpired, lootId, requestId));
                                log($"PICKUP_DENY reason=EXPIRED char={charId:N} loot={lootId:N} req={requestId}");
                                break;

                            default:
                                string errCode = claim.Status switch
                                {
                                    LootClaimStatus.OwnerProtected => InventoryProtocol.ErrOwnerProtected,
                                    LootClaimStatus.WrongMap => InventoryProtocol.ErrWrongMap,
                                    LootClaimStatus.InventoryFull => InventoryProtocol.ErrInvFull,
                                    LootClaimStatus.AlreadyClaimed => InventoryProtocol.ErrAlreadyClaimed,
                                    LootClaimStatus.Unauthorized => InventoryProtocol.ErrUnauthorized,
                                    _ => InventoryProtocol.ErrNotFound
                                };
                                if (claim.Status == LootClaimStatus.AlreadyClaimed &&
                                    worldLoot.TryGetActive(lootId, out var staleInst) && staleInst != null)
                                {
                                    string? removeLine = worldLoot.MarkClaimedAndRemove(
                                        lootId, charId, requestId, string.Empty, 0, claim.ResultingRevision);
                                    if (!string.IsNullOrEmpty(removeLine))
                                        BroadcastMapLineLocked(staleInst.Record.MapId, removeLine, isMonster: false, excludedPeerIds: null);
                                }
                                if (sessionNow != null && sessionNow.SyncEnabled)
                                    sessionNow.Enqueue(InventoryProtocol.FormatPickupErr(errCode, lootId, requestId));
                                log($"PICKUP_DENY reason={errCode} char={charId:N} loot={lootId:N} req={requestId}");
                                break;
                        }
                    }
                }
                catch (Exception ex)
                {
                    lock (gate)
                    {
                        if (worldLoot.TryGetActive(lootId, out var activeInst) && activeInst != null && activeInst.PendingClaims > 0)
                            activeInst.PendingClaims--;
                        if (bySession.TryGetValue(sessionId, out var p) && p.SyncEnabled)
                            p.Enqueue(InventoryProtocol.FormatPickupErr(InventoryProtocol.ErrStorage, lootId, requestId));
                    }
                    log($"PICKUP_FAILED char={charId:N} loot={lootId:N} req={requestId} error={ex.GetType().Name}");
                }
                finally
                {
                    lock (gate)
                    {
                        if (pendingByCharacter.GetValueOrDefault(charId) == job)
                            pendingByCharacter.Remove(charId);
                        if (pendingByLoot.GetValueOrDefault(lootId) == job)
                            pendingByLoot.Remove(lootId);
                    }
                    Interlocked.Decrement(ref rewardDepth);
                }
            });

            pendingByCharacter[charId] = job;
            pendingByLoot[lootId] = job;
            player.PendingRewards = job;
            dispatched = true;
        }

    Done:
        DispatchImmediatePersistence(persistAfterLock);
        metrics.RecordPickupProcessing(Stopwatch.GetElapsedTime(procStart).TotalMilliseconds);
        return dispatched;
    }
}
