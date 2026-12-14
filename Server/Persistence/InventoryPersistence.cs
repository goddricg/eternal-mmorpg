using System.Globalization;
using Eternal.Server.Inventory;
using Eternal.Shared;
using Microsoft.Data.Sqlite;

namespace Eternal.Server.Persistence;

internal sealed partial class SqlitePersistenceStore
{
    public CharacterInventorySnapshot LoadCharacterInventory(Guid characterId)
    {
        if (characterId == Guid.Empty)
            throw new PersistenceException("Invalid character ID for inventory load.");

        lock (dbLock)
        {
            try
            {
                using var conn = OpenConfiguredConnection();
                using var tx = BeginImmediate(conn);
                var snapshot = ReadInventoryLocked(conn, tx, characterId);
                tx.Commit();
                return snapshot;
            }
            catch (PersistenceException) { throw; }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or FormatException)
            {
                throw new PersistenceException($"LoadCharacterInventory failed: {ex.Message}", inner: ex);
            }
        }
    }

    // Internal test hook allowing DB capacity override on isolated test databases without hardcoding items/slots.
    internal void SetCharacterInventoryCapacity(Guid characterId, int capacity)
    {
        if (capacity < InventoryConstants.MinCapacity || capacity > InventoryConstants.MaxCapacity)
            throw new ArgumentOutOfRangeException(nameof(capacity));
        lock (dbLock)
        {
            using var conn = OpenConfiguredConnection();
            using var tx = BeginImmediate(conn);
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                UPDATE character_inventory_meta
                SET capacity = $cap, updated_utc = $now
                WHERE character_id = $cid
                """;
            cmd.Parameters.AddWithValue("$cap", capacity);
            cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$cid", characterId.ToString("N"));
            if (cmd.ExecuteNonQuery() != 1)
                throw new PersistenceException($"Character inventory meta missing for {characterId:N}");
            tx.Commit();
        }
    }

    // Read-only durable claim receipt replay path for loot absent from live runtime cache.
    // Strictly refuses to convert an untracked ACTIVE world_loot row into a new claim without runtime validation.
    public LootClaimResult TryReplayLootClaim(
        Guid lootId,
        string requestId,
        Guid claimerAccountId,
        Guid claimerCharacterId)
    {
        if (lootId == Guid.Empty || !InventoryProtocol.IsValidRequestId(requestId) ||
            claimerAccountId == Guid.Empty || claimerCharacterId == Guid.Empty)
            throw new PersistenceException("Invalid loot replay arguments.");

        string lidStr = lootId.ToString("N");
        string cidStr = claimerCharacterId.ToString("N");
        string aidStr = claimerAccountId.ToString("N");

        lock (dbLock)
        {
            try
            {
                using var conn = OpenConfiguredConnection();
                using var tx = BeginImmediate(conn);
                DateTime nowUtc = DateTime.UtcNow;

                using (var ownCmd = conn.CreateCommand())
                {
                    ownCmd.Transaction = tx;
                    ownCmd.CommandText = "SELECT 1 FROM characters WHERE character_id = $cid AND account_id = $aid LIMIT 1;";
                    ownCmd.Parameters.AddWithValue("$cid", cidStr);
                    ownCmd.Parameters.AddWithValue("$aid", aidStr);
                    if (ownCmd.ExecuteScalar() == null)
                    {
                        tx.Rollback();
                        return new LootClaimResult(
                            LootClaimStatus.Unauthorized, lootId, requestId, string.Empty,
                            string.Empty, 0, 0, Array.Empty<InventorySlotMutation>(), false, nowUtc);
                    }
                }

                using (var claimCheck = conn.CreateCommand())
                {
                    claimCheck.Transaction = tx;
                    claimCheck.CommandText = """
                        SELECT request_id, claimer_character_id, item_definition_id,
                               granted_quantity, claimed_utc
                        FROM loot_claims
                        WHERE loot_id = $lid
                        LIMIT 1;
                        """;
                    claimCheck.Parameters.AddWithValue("$lid", lidStr);
                    using var r = claimCheck.ExecuteReader();
                    if (r.Read())
                    {
                        string prevReq = r.GetString(0);
                        Guid prevClaimer = Guid.ParseExact(r.GetString(1), "N");
                        string prevItem = r.GetString(2);
                        int prevQty = r.GetInt32(3);
                        DateTime prevUtc = DateTime.Parse(r.GetString(4), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
                        r.Close();

                        if (prevClaimer == claimerCharacterId && string.Equals(prevReq, requestId, StringComparison.Ordinal))
                        {
                            var currentInv = ReadInventoryLocked(conn, tx, claimerCharacterId);
                            tx.Commit();
                            return new LootClaimResult(
                                LootClaimStatus.Ok, lootId, requestId, string.Empty,
                                prevItem, prevQty, currentInv.Revision, Array.Empty<InventorySlotMutation>(), true, prevUtc);
                        }

                        tx.Rollback();
                        return new LootClaimResult(
                            LootClaimStatus.AlreadyClaimed, lootId, requestId, string.Empty,
                            string.Empty, 0, 0, Array.Empty<InventorySlotMutation>(), false, nowUtc);
                    }
                }

                using (var lootCmd = conn.CreateCommand())
                {
                    lootCmd.Transaction = tx;
                    lootCmd.CommandText = "SELECT map_id, state, expires_utc FROM world_loot WHERE loot_id = $lid LIMIT 1;";
                    lootCmd.Parameters.AddWithValue("$lid", lidStr);
                    using var lr = lootCmd.ExecuteReader();
                    if (!lr.Read())
                    {
                        lr.Close();
                        tx.Rollback();
                        return new LootClaimResult(
                            LootClaimStatus.NotFound, lootId, requestId, string.Empty,
                            string.Empty, 0, 0, Array.Empty<InventorySlotMutation>(), false, nowUtc);
                    }

                    string lootMapId = lr.GetString(0);
                    string lootState = lr.GetString(1);
                    DateTime expiresUtc = DateTime.Parse(lr.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime();
                    lr.Close();

                    if (string.Equals(lootState, "CLAIMED", StringComparison.Ordinal))
                    {
                        tx.Rollback();
                        return new LootClaimResult(
                            LootClaimStatus.AlreadyClaimed, lootId, requestId, lootMapId,
                            string.Empty, 0, 0, Array.Empty<InventorySlotMutation>(), false, nowUtc);
                    }
                    if (string.Equals(lootState, "EXPIRED", StringComparison.Ordinal) || expiresUtc <= nowUtc)
                    {
                        if (string.Equals(lootState, "ACTIVE", StringComparison.Ordinal))
                        {
                            using var expCmd = conn.CreateCommand();
                            expCmd.Transaction = tx;
                            expCmd.CommandText = "UPDATE world_loot SET state = 'EXPIRED' WHERE loot_id = $lid AND state = 'ACTIVE';";
                            expCmd.Parameters.AddWithValue("$lid", lidStr);
                            expCmd.ExecuteNonQuery();
                            tx.Commit();
                        }
                        else
                        {
                            tx.Rollback();
                        }
                        return new LootClaimResult(
                            LootClaimStatus.Expired, lootId, requestId, lootMapId,
                            string.Empty, 0, 0, Array.Empty<InventorySlotMutation>(), false, nowUtc);
                    }

                    // Untracked ACTIVE row in DB without live runtime state must NOT bypass runtime pickup validation.
                    tx.Rollback();
                    return new LootClaimResult(
                        LootClaimStatus.NotFound, lootId, requestId, lootMapId,
                        string.Empty, 0, 0, Array.Empty<InventorySlotMutation>(), false, nowUtc);
                }
            }
            catch (PersistenceException) { throw; }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or FormatException)
            {
                throw new PersistenceException($"TryReplayLootClaim failed: {ex.Message}", inner: ex);
            }
        }
    }

    // Single SQLite BEGIN IMMEDIATE transaction claiming ground loot and adding the item to
    // the character's persistent inventory atomically (all-or-nothing, idempotent by loot_id + request_id).
    // Linearization point: utcClock is sampled strictly AFTER acquiring SQLite's exclusive BEGIN IMMEDIATE lock.
    public LootClaimResult CommitLootClaim(
        Guid lootId,
        string requestId,
        Guid claimerAccountId,
        Guid claimerCharacterId,
        string claimerMapId,
        float claimerPosX,
        float claimerPosZ,
        float maxPickupRange,
        bool claimerIsAlive,
        Func<DateTime>? utcClock = null,
        Func<string, ItemDefinition?>? itemResolver = null)
    {
        if (lootId == Guid.Empty || !InventoryProtocol.IsValidRequestId(requestId) ||
            claimerAccountId == Guid.Empty || claimerCharacterId == Guid.Empty ||
            string.IsNullOrEmpty(claimerMapId) || !float.IsFinite(maxPickupRange) || maxPickupRange <= 0f)
            throw new PersistenceException("Invalid loot claim arguments.");

        string lidStr = lootId.ToString("N");
        string cidStr = claimerCharacterId.ToString("N");
        string aidStr = claimerAccountId.ToString("N");
        var clock = utcClock ?? (static () => DateTime.UtcNow);
        var resolver = itemResolver ?? (id => ItemCatalog.TryGet(id, out var d) ? d : null);

        lock (dbLock)
        {
            try
            {
                using var conn = OpenConfiguredConnection();
                using var tx = BeginImmediate(conn);

                // Linearization Point: evaluate authoritative server UTC AFTER acquiring exclusive write lock.
                DateTime rawNow = clock();
                DateTime nowUtc = rawNow.Kind == DateTimeKind.Utc ? rawNow : rawNow.ToUniversalTime();
                string nowIso = nowUtc.ToString("O", CultureInfo.InvariantCulture);

                // 1. Verify Character Ownership against Account ID.
                using (var ownCmd = conn.CreateCommand())
                {
                    ownCmd.Transaction = tx;
                    ownCmd.CommandText = "SELECT 1 FROM characters WHERE character_id = $cid AND account_id = $aid LIMIT 1;";
                    ownCmd.Parameters.AddWithValue("$cid", cidStr);
                    ownCmd.Parameters.AddWithValue("$aid", aidStr);
                    if (ownCmd.ExecuteScalar() == null)
                    {
                        tx.Rollback();
                        return new LootClaimResult(
                            LootClaimStatus.Unauthorized, lootId, requestId, string.Empty,
                            string.Empty, 0, 0, Array.Empty<InventorySlotMutation>(), false, nowUtc);
                    }
                }

                // 2. Check existing durable claim receipt FIRST for strict idempotency / duplicate-pickup blocking.
                using (var claimCheck = conn.CreateCommand())
                {
                    claimCheck.Transaction = tx;
                    claimCheck.CommandText = """
                        SELECT request_id, claimer_character_id, item_definition_id,
                               granted_quantity, resulting_revision, claimed_utc
                        FROM loot_claims
                        WHERE loot_id = $lid
                        LIMIT 1;
                        """;
                    claimCheck.Parameters.AddWithValue("$lid", lidStr);
                    using var r = claimCheck.ExecuteReader();
                    if (r.Read())
                    {
                        string prevReq = r.GetString(0);
                        Guid prevClaimer = Guid.ParseExact(r.GetString(1), "N");
                        string prevItem = r.GetString(2);
                        int prevQty = r.GetInt32(3);
                        long prevRev = r.GetInt64(4);
                        DateTime prevUtc = DateTime.Parse(r.GetString(5), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
                        r.Close();

                        if (prevClaimer == claimerCharacterId && string.Equals(prevReq, requestId, StringComparison.Ordinal))
                        {
                            // Idempotent retry by exact same claimer + request_id.
                            var currentInv = ReadInventoryLocked(conn, tx, claimerCharacterId);
                            tx.Commit();
                            return new LootClaimResult(
                                LootClaimStatus.Ok, lootId, requestId, claimerMapId,
                                prevItem, prevQty, currentInv.Revision, Array.Empty<InventorySlotMutation>(), true, prevUtc);
                        }

                        tx.Rollback();
                        return new LootClaimResult(
                            LootClaimStatus.AlreadyClaimed, lootId, requestId, string.Empty,
                            string.Empty, 0, 0, Array.Empty<InventorySlotMutation>(), false, nowUtc);
                    }
                }

                // 2b. Verify claimer alive state (both runtime session alive flag and persisted HP > 0).
                if (!claimerIsAlive)
                {
                    tx.Rollback();
                    return new LootClaimResult(
                        LootClaimStatus.Dead, lootId, requestId, string.Empty,
                        string.Empty, 0, 0, Array.Empty<InventorySlotMutation>(), false, nowUtc);
                }
                using (var hpCmd = conn.CreateCommand())
                {
                    hpCmd.Transaction = tx;
                    hpCmd.CommandText = "SELECT current_hp FROM character_stats WHERE character_id = $cid LIMIT 1;";
                    hpCmd.Parameters.AddWithValue("$cid", cidStr);
                    object? hpObj = hpCmd.ExecuteScalar();
                    if (hpObj != null && hpObj != DBNull.Value && Convert.ToInt32(hpObj, CultureInfo.InvariantCulture) <= 0)
                    {
                        tx.Rollback();
                        return new LootClaimResult(
                            LootClaimStatus.Dead, lootId, requestId, string.Empty,
                            string.Empty, 0, 0, Array.Empty<InventorySlotMutation>(), false, nowUtc);
                    }
                }

                // 3. Load and verify world_loot state, map, position distance, expiration & owner-protection inside transaction.
                Guid lootOwnerCharId;
                string itemDefId;
                int qty;
                string lootMapId;
                double lootPosX;
                double lootPosZ;
                string lootState;
                DateTime protectedUntilUtc;
                DateTime expiresUtc;

                using (var lootCmd = conn.CreateCommand())
                {
                    lootCmd.Transaction = tx;
                    lootCmd.CommandText = """
                        SELECT owner_character_id, item_definition_id, quantity, map_id, pos_x, pos_z, state,
                               protected_until_utc, expires_utc
                        FROM world_loot
                        WHERE loot_id = $lid
                        LIMIT 1;
                        """;
                    lootCmd.Parameters.AddWithValue("$lid", lidStr);
                    using var lr = lootCmd.ExecuteReader();
                    if (!lr.Read())
                    {
                        lr.Close();
                        tx.Rollback();
                        return new LootClaimResult(
                            LootClaimStatus.NotFound, lootId, requestId, string.Empty,
                            string.Empty, 0, 0, Array.Empty<InventorySlotMutation>(), false, nowUtc);
                    }
                    lootOwnerCharId = Guid.ParseExact(lr.GetString(0), "N");
                    itemDefId = lr.GetString(1);
                    qty = lr.GetInt32(2);
                    lootMapId = lr.GetString(3);
                    lootPosX = lr.GetDouble(4);
                    lootPosZ = lr.GetDouble(5);
                    lootState = lr.GetString(6);
                    string rawProt = lr.IsDBNull(7) ? lr.GetString(8) : lr.GetString(7);
                    protectedUntilUtc = DateTime.Parse(rawProt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime();
                    expiresUtc = DateTime.Parse(lr.GetString(8), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime();
                }

                if (string.Equals(lootState, "CLAIMED", StringComparison.Ordinal))
                {
                    tx.Rollback();
                    return new LootClaimResult(
                        LootClaimStatus.AlreadyClaimed, lootId, requestId, lootMapId,
                        string.Empty, 0, 0, Array.Empty<InventorySlotMutation>(), false, nowUtc);
                }
                if (string.Equals(lootState, "EXPIRED", StringComparison.Ordinal))
                {
                    tx.Rollback();
                    return new LootClaimResult(
                        LootClaimStatus.Expired, lootId, requestId, lootMapId,
                        string.Empty, 0, 0, Array.Empty<InventorySlotMutation>(), false, nowUtc);
                }

                // Strict Expiration-vs-Claim ordering evaluated at SQLite BEGIN IMMEDIATE linearization point.
                if (expiresUtc <= nowUtc)
                {
                    using var expireNow = conn.CreateCommand();
                    expireNow.Transaction = tx;
                    expireNow.CommandText = "UPDATE world_loot SET state = 'EXPIRED' WHERE loot_id = $lid AND state = 'ACTIVE';";
                    expireNow.Parameters.AddWithValue("$lid", lidStr);
                    expireNow.ExecuteNonQuery();
                    tx.Commit();
                    return new LootClaimResult(
                        LootClaimStatus.Expired, lootId, requestId, lootMapId,
                        string.Empty, 0, 0, Array.Empty<InventorySlotMutation>(), false, nowUtc);
                }

                if (!string.Equals(lootMapId, claimerMapId, StringComparison.Ordinal))
                {
                    tx.Rollback();
                    return new LootClaimResult(
                        LootClaimStatus.WrongMap, lootId, requestId, lootMapId,
                        string.Empty, 0, 0, Array.Empty<InventorySlotMutation>(), false, nowUtc);
                }

                if (!float.IsFinite(claimerPosX) || !float.IsFinite(claimerPosZ))
                {
                    tx.Rollback();
                    return new LootClaimResult(
                        LootClaimStatus.OutOfRange, lootId, requestId, lootMapId,
                        string.Empty, 0, 0, Array.Empty<InventorySlotMutation>(), false, nowUtc);
                }
                double dx = (double)claimerPosX - lootPosX;
                double dz = (double)claimerPosZ - lootPosZ;
                if ((dx * dx + dz * dz) > (double)maxPickupRange * maxPickupRange)
                {
                    tx.Rollback();
                    return new LootClaimResult(
                        LootClaimStatus.OutOfRange, lootId, requestId, lootMapId,
                        string.Empty, 0, 0, Array.Empty<InventorySlotMutation>(), false, nowUtc);
                }

                if (protectedUntilUtc > nowUtc && lootOwnerCharId != claimerCharacterId)
                {
                    tx.Rollback();
                    return new LootClaimResult(
                        LootClaimStatus.OwnerProtected, lootId, requestId, lootMapId,
                        string.Empty, 0, 0, Array.Empty<InventorySlotMutation>(), false, nowUtc);
                }

                var itemDef = resolver(itemDefId);
                if (itemDef == null || !itemDef.IsValid(out _) || qty <= 0)
                    throw new PersistenceException($"Invalid persisted item definition '{itemDefId}' on loot {lidStr}.");

                // 4. Plan All-or-Nothing stack/slot allocation against character_inventory.
                var inv = ReadInventoryLocked(conn, tx, claimerCharacterId);
                var plan = InventoryPlanner.PlanAdd(inv.Slots, inv.Capacity, inv.Revision, itemDef, qty);
                if (!plan.Fits)
                {
                    tx.Rollback();
                    return new LootClaimResult(
                        LootClaimStatus.InventoryFull, lootId, requestId, lootMapId,
                        itemDefId, 0, inv.Revision, Array.Empty<InventorySlotMutation>(), false, nowUtc);
                }

                // 5. Claim world_loot atomically (WHERE state = 'ACTIVE' prevents concurrent/background races).
                using (var claimLootCmd = conn.CreateCommand())
                {
                    claimLootCmd.Transaction = tx;
                    claimLootCmd.CommandText = "UPDATE world_loot SET state = 'CLAIMED' WHERE loot_id = $lid AND state = 'ACTIVE';";
                    claimLootCmd.Parameters.AddWithValue("$lid", lidStr);
                    if (claimLootCmd.ExecuteNonQuery() != 1)
                        throw new PersistenceException("Concurrent loot state conflict during claim.");
                }

                using (var insClaim = conn.CreateCommand())
                {
                    insClaim.Transaction = tx;
                    insClaim.CommandText = """
                        INSERT INTO loot_claims(
                            loot_id, request_id, claimer_character_id,
                            item_definition_id, granted_quantity, resulting_revision, claimed_utc
                        )
                        VALUES ($lid, $req, $cid, $item, $qty, $rev, $now);
                        """;
                    insClaim.Parameters.AddWithValue("$lid", lidStr);
                    insClaim.Parameters.AddWithValue("$req", requestId);
                    insClaim.Parameters.AddWithValue("$cid", cidStr);
                    insClaim.Parameters.AddWithValue("$item", itemDefId);
                    insClaim.Parameters.AddWithValue("$qty", qty);
                    insClaim.Parameters.AddWithValue("$rev", plan.NewRevision);
                    insClaim.Parameters.AddWithValue("$now", nowIso);
                    insClaim.ExecuteNonQuery();
                }

                // 6. Apply inventory slot merges and new slot inserts cleanly.
                using var insSlot = conn.CreateCommand();
                insSlot.Transaction = tx;
                insSlot.CommandText = """
                    INSERT INTO character_inventory(character_id, slot_index, item_definition_id, quantity, item_instance_id, updated_utc)
                    VALUES ($cid, $slot, $item, $qty, $inst, $now);
                    """;
                var pInsCid = insSlot.Parameters.Add("$cid", SqliteType.Text);
                var pInsSlot = insSlot.Parameters.Add("$slot", SqliteType.Integer);
                var pInsItem = insSlot.Parameters.Add("$item", SqliteType.Text);
                var pInsQty = insSlot.Parameters.Add("$qty", SqliteType.Integer);
                var pInsInst = insSlot.Parameters.Add("$inst", SqliteType.Text);
                var pInsNow = insSlot.Parameters.Add("$now", SqliteType.Text);
                pInsCid.Value = cidStr;
                pInsNow.Value = nowIso;

                using var updSlot = conn.CreateCommand();
                updSlot.Transaction = tx;
                updSlot.CommandText = """
                    UPDATE character_inventory
                    SET quantity = $qty, updated_utc = $now
                    WHERE character_id = $cid AND slot_index = $slot AND item_definition_id = $item AND quantity = $prev;
                    """;
                var pUpdQty = updSlot.Parameters.Add("$qty", SqliteType.Integer);
                var pUpdNow = updSlot.Parameters.Add("$now", SqliteType.Text);
                var pUpdCid = updSlot.Parameters.Add("$cid", SqliteType.Text);
                var pUpdSlot = updSlot.Parameters.Add("$slot", SqliteType.Integer);
                var pUpdItem = updSlot.Parameters.Add("$item", SqliteType.Text);
                var pUpdPrev = updSlot.Parameters.Add("$prev", SqliteType.Integer);
                pUpdNow.Value = nowIso;
                pUpdCid.Value = cidStr;

                for (int i = 0; i < plan.Mutations.Count; i++)
                {
                    var m = plan.Mutations[i];
                    if (m.IsInsert)
                    {
                        pInsSlot.Value = m.SlotIndex;
                        pInsItem.Value = m.ItemDefinitionId;
                        pInsQty.Value = m.NewQuantity;
                        pInsInst.Value = m.ItemInstanceId.ToString("N");
                        insSlot.ExecuteNonQuery();
                    }
                    else
                    {
                        pUpdQty.Value = m.NewQuantity;
                        pUpdSlot.Value = m.SlotIndex;
                        pUpdItem.Value = m.ItemDefinitionId;
                        pUpdPrev.Value = m.PreviousQuantity;
                        if (updSlot.ExecuteNonQuery() != 1)
                            throw new PersistenceException("Concurrent inventory stack update mismatch.");
                    }
                }

                // 7. Bump character inventory revision cleanly inside the same transaction.
                using (var metaCmd = conn.CreateCommand())
                {
                    metaCmd.Transaction = tx;
                    metaCmd.CommandText = """
                        UPDATE character_inventory_meta
                        SET revision = $newRev, updated_utc = $now
                        WHERE character_id = $cid AND revision = $oldRev;
                        """;
                    metaCmd.Parameters.AddWithValue("$newRev", plan.NewRevision);
                    metaCmd.Parameters.AddWithValue("$now", nowIso);
                    metaCmd.Parameters.AddWithValue("$cid", cidStr);
                    metaCmd.Parameters.AddWithValue("$oldRev", inv.Revision);
                    if (metaCmd.ExecuteNonQuery() != 1)
                        throw new PersistenceException("Concurrent inventory revision mismatch.");
                }

                tx.Commit();
                return new LootClaimResult(
                    LootClaimStatus.Ok, lootId, requestId, lootMapId,
                    itemDefId, qty, plan.NewRevision, plan.Mutations, false, nowUtc);
            }
            catch (PersistenceException) { throw; }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or OverflowException or FormatException or ArgumentOutOfRangeException)
            {
                throw new PersistenceException($"CommitLootClaim failed: {ex.Message}", inner: ex);
            }
        }
    }

    private static CharacterInventorySnapshot ReadInventoryLocked(SqliteConnection conn, SqliteTransaction tx, Guid characterId)
    {
        string cidStr = characterId.ToString("N");
        int capacity;
        long revision;

        using (var metaCmd = conn.CreateCommand())
        {
            metaCmd.Transaction = tx;
            metaCmd.CommandText = """
                SELECT capacity, revision
                FROM character_inventory_meta
                WHERE character_id = $cid
                LIMIT 1;
                """;
            metaCmd.Parameters.AddWithValue("$cid", cidStr);
            using var mr = metaCmd.ExecuteReader();
            if (!mr.Read())
                throw new PersistenceException($"Inventory metadata not found for character {cidStr}.");
            capacity = mr.GetInt32(0);
            revision = mr.GetInt64(1);
        }

        var slots = new List<InventorySlotRecord>();
        using (var slotsCmd = conn.CreateCommand())
        {
            slotsCmd.Transaction = tx;
            slotsCmd.CommandText = """
                SELECT slot_index, item_definition_id, quantity, item_instance_id, updated_utc
                FROM character_inventory
                WHERE character_id = $cid
                ORDER BY slot_index ASC;
                """;
            slotsCmd.Parameters.AddWithValue("$cid", cidStr);
            using var sr = slotsCmd.ExecuteReader();
            while (sr.Read())
            {
                DateTime updated = DateTime.Parse(sr.GetString(4), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime();
                slots.Add(new InventorySlotRecord(
                    characterId,
                    sr.GetInt32(0),
                    sr.GetString(1),
                    sr.GetInt32(2),
                    Guid.ParseExact(sr.GetString(3), "N"),
                    updated));
            }
        }

        return new CharacterInventorySnapshot(characterId, capacity, revision, slots);
    }
}
