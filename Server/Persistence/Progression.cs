using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Eternal.Shared;
using Microsoft.Data.Sqlite;

namespace Eternal.Server.Persistence;

// Prototype thresholds are costs within each level, not cumulative experience.
internal readonly record struct Progress(int Level, long Exp)
{
    public static int Required(int level) => level switch
    {
        < StatCalculator.MinLevel or > StatCalculator.MaxLevel => throw new ArgumentOutOfRangeException(nameof(level)),
        StatCalculator.MaxLevel => 0,
        _ => 100 * level
    };

    public Progress Gain(long amount)
    {
        if (amount <= 0 || Exp < 0 || Exp >= Math.Max(1, Required(Level)))
            throw new ArgumentOutOfRangeException(nameof(amount));
        long remaining = checked(Exp + amount);
        int level = Level;
        while (level < StatCalculator.MaxLevel && remaining >= Required(level))
            remaining -= Required(level++);
        return new(level, level == StatCalculator.MaxLevel ? 0 : remaining);
    }
}

internal sealed record KillReward(Guid Run, long Outcome, Guid Account, Guid Character,
    string Definition, int Entity, int Generation)
{
    public int Amount => Definition == MonsterCatalog.TestMonster001Id ? 25 : 0;
}

internal readonly record struct DamageCredit(Guid Account, Guid Character, int Damage);

internal readonly record struct RewardResult(Progress State, int Gain, int Levels, bool Duplicate, double CalculationMs);

internal sealed partial class SqlitePersistenceStore
{
    public RewardResult CommitReward(KillReward reward) =>
        CommitShares(reward, [new(reward.Account, reward.Character, 1)])[reward.Character];

    public IReadOnlyDictionary<Guid, RewardResult> CommitShares(KillReward reward, IReadOnlyList<DamageCredit> credits) =>
        CommitKillSettlement(reward, credits, lootPlan: null).Rewards;

    // Single SQLite BEGIN IMMEDIATE transaction committing EXP shares, level-up vitals refills,
    // and durable loot outcomes (including no-drop records) atomically with full rollback on error.
    public KillSettlementResult CommitKillSettlement(
        KillReward reward,
        IReadOnlyList<DamageCredit> credits,
        LootRollPlan? lootPlan)
    {
        if (!credits.Any(c => c.Character == reward.Character && c.Account == reward.Account) ||
            credits.Any(c => c.Damage <= 0) || credits.Select(c => c.Character).Distinct().Count() != credits.Count)
            throw new PersistenceException("Invalid contribution list");
        if (reward.Run == Guid.Empty || reward.Outcome <= 0 || reward.Generation <= 0 ||
            !MonsterProtocol.IsMonsterEntityId(reward.Entity) || reward.Amount <= 0)
            throw new PersistenceException("Invalid kill identity or definition");

        if (lootPlan != null)
            ValidateLootPlan(lootPlan);

        lock (dbLock)
        {
            try
            {
                using var conn = OpenConfiguredConnection();
                using var tx = BeginImmediate(conn);
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                string runStr = reward.Run.ToString("N");
                cmd.Parameters.AddWithValue("$char", reward.Character.ToString("N"));
                cmd.Parameters.AddWithValue("$owner", reward.Account.ToString("N"));
                cmd.Parameters.AddWithValue("$run", runStr);
                cmd.Parameters.AddWithValue("$event", reward.Outcome);
                cmd.Parameters.AddWithValue("$def", reward.Definition);
                cmd.Parameters.AddWithValue("$entity", reward.Entity);
                cmd.Parameters.AddWithValue("$gen", reward.Generation);
                cmd.Parameters.AddWithValue("$amount", reward.Amount);
                long total = credits.Sum(c => (long)c.Damage);
                long product(DamageCredit c) => (long)c.Damage * reward.Amount;
                var amounts = credits.ToDictionary(c => c.Character, c => (int)(product(c) / total));
                int remaining = reward.Amount - amounts.Values.Sum();
                foreach (var c in credits.OrderByDescending(c => product(c) % total).Take(remaining))
                    amounts[c.Character]++;

                cmd.CommandText = "INSERT INTO reward_receipts(run_id,outcome_id,character_id,definition,entity,generation,amount) VALUES($run,$event,$char,$def,$entity,$gen,$amount) ON CONFLICT(run_id,outcome_id) DO NOTHING";
                bool duplicate = cmd.ExecuteNonQuery() == 0;
                if (duplicate)
                {
                    cmd.CommandText = "SELECT 1 FROM reward_receipts WHERE run_id=$run AND outcome_id=$event AND character_id=$char AND definition=$def AND entity=$entity AND generation=$gen AND amount=$amount";
                    if (cmd.ExecuteScalar() == null) throw new PersistenceException("Conflicting reward receipt");
                    cmd.CommandText = "SELECT count(*) FROM reward_shares WHERE run_id=$run AND outcome_id=$event";
                    if ((long)cmd.ExecuteScalar()! != credits.Count) throw new PersistenceException("Conflicting allocation");
                }

                var results = new Dictionary<Guid, RewardResult>();
                foreach (var credit in credits)
                {
                    cmd.Parameters["$char"].Value = credit.Character.ToString("N");
                    cmd.Parameters["$owner"].Value = credit.Account.ToString("N");
                    cmd.Parameters["$amount"].Value = amounts[credit.Character];
                    cmd.Parameters.AddWithValue("$damage", credit.Damage);
                    cmd.CommandText = duplicate
                        ? "SELECT 1 FROM reward_shares WHERE run_id=$run AND outcome_id=$event AND character_id=$char AND amount=$amount AND (damage=$damage OR damage=0)"
                        : "INSERT INTO reward_shares VALUES($run,$event,$char,$damage,$amount) RETURNING 1";
                    if (cmd.ExecuteScalar() == null) throw new PersistenceException("Conflicting share");
                    cmd.Parameters.RemoveAt("$damage");

                    cmd.CommandText = "SELECT level,exp,class_id,stat_str,stat_agi,stat_vit,stat_int,stat_dex,stat_luk FROM character_stats JOIN characters USING(character_id) WHERE character_id=$char AND account_id=$owner";
                    Progress before;
                    string classId;
                    BaseStats stats;
                    using (var r = cmd.ExecuteReader())
                    {
                        if (!r.Read()) throw new PersistenceException("Reward ownership mismatch");
                        before = new(r.GetInt32(0), r.GetInt64(1));
                        classId = r.GetString(2);
                        stats = new(r.GetInt32(3), r.GetInt32(4), r.GetInt32(5), r.GetInt32(6), r.GetInt32(7), r.GetInt32(8));
                    }

                    int gain = duplicate || before.Level == StatCalculator.MaxLevel ? 0 : amounts[credit.Character];
                    long start = Stopwatch.GetTimestamp();
                    var after = gain == 0 ? before : before.Gain(gain);
                    var max = StatCalculator.Compute(classId, after.Level, stats);
                    results.Add(credit.Character, new(after, gain, after.Level - before.Level, duplicate,
                        Stopwatch.GetElapsedTime(start).TotalMilliseconds));
                    if (gain == 0) continue;
                    using var update = conn.CreateCommand();
                    update.Transaction = tx;
                    update.CommandText = """
                        UPDATE character_stats SET level=$level, exp=$exp, updated_utc=$now,
                            current_hp=CASE WHEN level<$level AND current_hp>0 THEN $hp ELSE current_hp END,
                            current_sp=CASE WHEN level<$level AND current_hp>0 THEN $sp ELSE current_sp END
                        WHERE character_id=$char
                        """;
                    update.Parameters.AddWithValue("$level", after.Level);
                    update.Parameters.AddWithValue("$exp", after.Exp);
                    update.Parameters.AddWithValue("$hp", max.MaxHp);
                    update.Parameters.AddWithValue("$sp", max.MaxSp);
                    update.Parameters.AddWithValue("$char", credit.Character.ToString("N"));
                    update.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                    if (update.ExecuteNonQuery() != 1) throw new PersistenceException("Reward update failed");
                }

                bool lootRecorded = false;
                bool lootDuplicate = false;
                var spawnedLoot = new List<WorldLootRecord>();

                if (lootPlan != null)
                {
                    lootRecorded = true;
                    string ownerCharStr = lootPlan.OwnerCharacterId.ToString("N");
                    string ownerAcctStr = lootPlan.OwnerAccountId.ToString("N");
                    string canonicalOwnerName;

                    using (var ownerCheck = conn.CreateCommand())
                    {
                        ownerCheck.Transaction = tx;
                        ownerCheck.CommandText = "SELECT name FROM characters WHERE character_id=$cid AND account_id=$aid";
                        ownerCheck.Parameters.AddWithValue("$cid", ownerCharStr);
                        ownerCheck.Parameters.AddWithValue("$aid", ownerAcctStr);
                        object? rawName = ownerCheck.ExecuteScalar();
                        if (rawName is not string dbName || string.IsNullOrEmpty(dbName))
                            throw new PersistenceException("Loot ownership mismatch");
                        canonicalOwnerName = dbName;
                    }

                    DateTime createdUtc = lootPlan.CreatedUtc.Kind == DateTimeKind.Utc
                        ? lootPlan.CreatedUtc
                        : lootPlan.CreatedUtc.ToUniversalTime();
                    DateTime protectedUntilUtc = lootPlan.ProtectedUntilUtc.Kind == DateTimeKind.Utc
                        ? lootPlan.ProtectedUntilUtc
                        : lootPlan.ProtectedUntilUtc.ToUniversalTime();
                    DateTime expiresUtc = lootPlan.ExpiresUtc.Kind == DateTimeKind.Utc
                        ? lootPlan.ExpiresUtc
                        : lootPlan.ExpiresUtc.ToUniversalTime();
                    bool initiallyPublic = protectedUntilUtc <= createdUtc;
                    string createdIso = createdUtc.ToString("O", CultureInfo.InvariantCulture);
                    string protectedIso = protectedUntilUtc.ToString("O", CultureInfo.InvariantCulture);
                    string expiresIso = expiresUtc.ToString("O", CultureInfo.InvariantCulture);
                    string accessState = initiallyPublic ? "PUBLIC" : "PROTECTED";

                    using (var outcomeCmd = conn.CreateCommand())
                    {
                        outcomeCmd.Transaction = tx;
                        outcomeCmd.CommandText = """
                            INSERT INTO loot_outcomes(
                                run_id, outcome_id, owner_character_id, definition, entity, generation,
                                map_id, pos_x, pos_z, rolled_count, created_utc
                            )
                            VALUES($run, $event, $lchar, $def, $entity, $gen, $map, $ox, $oz, $cnt, $created)
                            ON CONFLICT(run_id, outcome_id) DO NOTHING
                            """;
                        outcomeCmd.Parameters.AddWithValue("$run", runStr);
                        outcomeCmd.Parameters.AddWithValue("$event", reward.Outcome);
                        outcomeCmd.Parameters.AddWithValue("$lchar", ownerCharStr);
                        outcomeCmd.Parameters.AddWithValue("$def", reward.Definition);
                        outcomeCmd.Parameters.AddWithValue("$entity", reward.Entity);
                        outcomeCmd.Parameters.AddWithValue("$gen", reward.Generation);
                        outcomeCmd.Parameters.AddWithValue("$map", lootPlan.MapId);
                        outcomeCmd.Parameters.AddWithValue("$ox", (double)lootPlan.OriginX);
                        outcomeCmd.Parameters.AddWithValue("$oz", (double)lootPlan.OriginZ);
                        outcomeCmd.Parameters.AddWithValue("$cnt", lootPlan.Items.Count);
                        outcomeCmd.Parameters.AddWithValue("$created", createdIso);
                        lootDuplicate = outcomeCmd.ExecuteNonQuery() == 0;
                    }

                    if (duplicate != lootDuplicate)
                        throw new PersistenceException("Conflicting reward and loot outcome state");

                    if (lootDuplicate)
                    {
                        using (var verifyCmd = conn.CreateCommand())
                        {
                            verifyCmd.Transaction = tx;
                            verifyCmd.CommandText = """
                                SELECT rolled_count FROM loot_outcomes
                                WHERE run_id=$run AND outcome_id=$event
                                  AND owner_character_id=$lchar AND definition=$def
                                  AND entity=$entity AND generation=$gen
                                """;
                            verifyCmd.Parameters.AddWithValue("$run", runStr);
                            verifyCmd.Parameters.AddWithValue("$event", reward.Outcome);
                            verifyCmd.Parameters.AddWithValue("$lchar", ownerCharStr);
                            verifyCmd.Parameters.AddWithValue("$def", reward.Definition);
                            verifyCmd.Parameters.AddWithValue("$entity", reward.Entity);
                            verifyCmd.Parameters.AddWithValue("$gen", reward.Generation);
                            if (verifyCmd.ExecuteScalar() == null)
                                throw new PersistenceException("Conflicting loot outcome");
                        }

                        using var readLoot = conn.CreateCommand();
                        readLoot.Transaction = tx;
                        readLoot.CommandText = """
                            SELECT loot_id, run_id, outcome_id, entry_index, owner_character_id, owner_name,
                                   item_definition_id, quantity, map_id, pos_x, pos_z,
                                   created_utc, protected_until_utc, expires_utc, access_state
                            FROM world_loot
                            WHERE run_id=$run AND outcome_id=$event
                            ORDER BY entry_index ASC
                            """;
                        readLoot.Parameters.AddWithValue("$run", runStr);
                        readLoot.Parameters.AddWithValue("$event", reward.Outcome);
                        using var reader = readLoot.ExecuteReader();
                        while (reader.Read())
                            spawnedLoot.Add(ReadWorldLoot(reader));
                    }
                    else if (lootPlan.Items.Count > 0)
                    {
                        using var insLoot = conn.CreateCommand();
                        insLoot.Transaction = tx;
                        insLoot.CommandText = """
                            INSERT INTO world_loot(
                                loot_id, run_id, outcome_id, entry_index, owner_character_id, owner_name,
                                item_definition_id, quantity, map_id, pos_x, pos_z, state,
                                created_utc, protected_until_utc, expires_utc, access_state
                            )
                            VALUES($lid, $run, $event, $idx, $lchar, $lname, $item, $qty, $map, $x, $z, 'ACTIVE', $created, $prot, $expires, $access)
                            """;
                        var pLid = insLoot.Parameters.Add("$lid", SqliteType.Text);
                        var pRun = insLoot.Parameters.Add("$run", SqliteType.Text);
                        var pEvt = insLoot.Parameters.Add("$event", SqliteType.Integer);
                        var pIdx = insLoot.Parameters.Add("$idx", SqliteType.Integer);
                        var pChar = insLoot.Parameters.Add("$lchar", SqliteType.Text);
                        var pName = insLoot.Parameters.Add("$lname", SqliteType.Text);
                        var pItem = insLoot.Parameters.Add("$item", SqliteType.Text);
                        var pQty = insLoot.Parameters.Add("$qty", SqliteType.Integer);
                        var pMap = insLoot.Parameters.Add("$map", SqliteType.Text);
                        var pX = insLoot.Parameters.Add("$x", SqliteType.Real);
                        var pZ = insLoot.Parameters.Add("$z", SqliteType.Real);
                        var pCreated = insLoot.Parameters.Add("$created", SqliteType.Text);
                        var pProt = insLoot.Parameters.Add("$prot", SqliteType.Text);
                        var pExpires = insLoot.Parameters.Add("$expires", SqliteType.Text);
                        var pAccess = insLoot.Parameters.Add("$access", SqliteType.Text);

                        pRun.Value = runStr;
                        pEvt.Value = reward.Outcome;
                        pChar.Value = ownerCharStr;
                        pName.Value = canonicalOwnerName;
                        pMap.Value = lootPlan.MapId;
                        pCreated.Value = createdIso;
                        pProt.Value = protectedIso;
                        pExpires.Value = expiresIso;
                        pAccess.Value = accessState;

                        for (int i = 0; i < lootPlan.Items.Count; i++)
                        {
                            var item = lootPlan.Items[i];
                            pLid.Value = item.LootId.ToString("N");
                            pIdx.Value = item.EntryIndex;
                            pItem.Value = item.ItemDefinitionId;
                            pQty.Value = item.Quantity;
                            pX.Value = (double)item.PosX;
                            pZ.Value = (double)item.PosZ;
                            insLoot.ExecuteNonQuery();

                            spawnedLoot.Add(new WorldLootRecord(
                                item.LootId,
                                reward.Run,
                                reward.Outcome,
                                item.EntryIndex,
                                lootPlan.OwnerCharacterId,
                                canonicalOwnerName,
                                item.ItemDefinitionId,
                                item.Quantity,
                                lootPlan.MapId,
                                item.PosX,
                                item.PosZ,
                                createdUtc,
                                protectedUntilUtc,
                                expiresUtc,
                                initiallyPublic));
                        }
                    }
                }

                tx.Commit();
                return new KillSettlementResult(results, lootRecorded, lootDuplicate, spawnedLoot);
            }
            catch (PersistenceException) { throw; }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or OverflowException or ArgumentOutOfRangeException)
            {
                throw new PersistenceException("Reward transaction failed", inner: ex);
            }
        }
    }

    public IReadOnlyList<WorldLootRecord> LoadActiveWorldLoot(DateTime utcNow)
    {
        DateTime nowUtc = utcNow.Kind == DateTimeKind.Utc ? utcNow : utcNow.ToUniversalTime();
        lock (dbLock)
        {
            try
            {
                using var conn = OpenConfiguredConnection();
                using var tx = BeginImmediate(conn);

                var active = new List<WorldLootRecord>();
                var expiredIds = new List<string>();
                var newlyPublicIds = new List<string>();

                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = """
                        SELECT loot_id, run_id, outcome_id, entry_index, owner_character_id, owner_name,
                               item_definition_id, quantity, map_id, pos_x, pos_z,
                               created_utc, protected_until_utc, expires_utc, access_state
                        FROM world_loot
                        WHERE state = 'ACTIVE'
                        ORDER BY created_utc ASC, entry_index ASC
                        """;
                    using var reader = cmd.ExecuteReader();
                    while (reader.Read())
                    {
                        var rec = ReadWorldLoot(reader);
                        if (rec.ExpiresUtc <= nowUtc ||
                            !ItemCatalog.TryGet(rec.ItemDefinitionId, out var def) ||
                            rec.Quantity < 1 || rec.Quantity > def.MaxStackSize ||
                            !Map.All.ContainsKey(rec.MapId))
                        {
                            expiredIds.Add(rec.LootId.ToString("N"));
                        }
                        else
                        {
                            bool isPublic = rec.IsPublic || rec.ProtectedUntilUtc <= nowUtc;
                            if (!rec.IsPublic && isPublic)
                                newlyPublicIds.Add(rec.LootId.ToString("N"));
                            active.Add(isPublic == rec.IsPublic ? rec : rec with { IsPublic = true });
                        }
                    }
                }

                if (expiredIds.Count > 0)
                {
                    using var expireCmd = conn.CreateCommand();
                    expireCmd.Transaction = tx;
                    expireCmd.CommandText = "UPDATE world_loot SET state = 'EXPIRED' WHERE loot_id = $id AND state = 'ACTIVE'";
                    var pId = expireCmd.Parameters.Add("$id", SqliteType.Text);
                    for (int i = 0; i < expiredIds.Count; i++)
                    {
                        pId.Value = expiredIds[i];
                        expireCmd.ExecuteNonQuery();
                    }
                }

                if (newlyPublicIds.Count > 0)
                {
                    using var pubCmd = conn.CreateCommand();
                    pubCmd.Transaction = tx;
                    pubCmd.CommandText = "UPDATE world_loot SET access_state = 'PUBLIC' WHERE loot_id = $id AND state = 'ACTIVE'";
                    var pId = pubCmd.Parameters.Add("$id", SqliteType.Text);
                    for (int i = 0; i < newlyPublicIds.Count; i++)
                    {
                        pId.Value = newlyPublicIds[i];
                        pubCmd.ExecuteNonQuery();
                    }
                }

                tx.Commit();
                return active;
            }
            catch (PersistenceException) { throw; }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or FormatException)
            {
                throw new PersistenceException($"LoadActiveWorldLoot failed: {ex.Message}", inner: ex);
            }
        }
    }

    public int MarkWorldLootPublic(IReadOnlyList<Guid> lootIds)
    {
        if (lootIds.Count == 0) return 0;
        lock (dbLock)
        {
            try
            {
                using var conn = OpenConfiguredConnection();
                using var tx = BeginImmediate(conn);
                int updated = 0;
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "UPDATE world_loot SET access_state = 'PUBLIC' WHERE loot_id = $id AND state = 'ACTIVE'";
                var pId = cmd.Parameters.Add("$id", SqliteType.Text);
                for (int i = 0; i < lootIds.Count; i++)
                {
                    pId.Value = lootIds[i].ToString("N");
                    updated += cmd.ExecuteNonQuery();
                }
                tx.Commit();
                return updated;
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
            {
                throw new PersistenceException($"MarkWorldLootPublic failed: {ex.Message}", inner: ex);
            }
        }
    }

    public int MarkWorldLootExpired(IReadOnlyList<Guid> lootIds)
    {
        if (lootIds.Count == 0) return 0;
        lock (dbLock)
        {
            try
            {
                using var conn = OpenConfiguredConnection();
                using var tx = BeginImmediate(conn);
                int updated = 0;
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "UPDATE world_loot SET state = 'EXPIRED' WHERE loot_id = $id AND state = 'ACTIVE'";
                var pId = cmd.Parameters.Add("$id", SqliteType.Text);
                for (int i = 0; i < lootIds.Count; i++)
                {
                    pId.Value = lootIds[i].ToString("N");
                    updated += cmd.ExecuteNonQuery();
                }
                tx.Commit();
                return updated;
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
            {
                throw new PersistenceException($"MarkWorldLootExpired failed: {ex.Message}", inner: ex);
            }
        }
    }

    private static void ValidateLootPlan(LootRollPlan plan)
    {
        if (plan.OwnerAccountId == Guid.Empty || plan.OwnerCharacterId == Guid.Empty)
            throw new PersistenceException("Invalid loot owner identity");
        if (string.IsNullOrEmpty(plan.MapId) || !Map.All.TryGetValue(plan.MapId, out var map))
            throw new PersistenceException("Invalid loot map");
        if (!WorldProtocol.IsFinite(plan.OriginX) || !WorldProtocol.IsFinite(plan.OriginZ) ||
            !map.Contains(new Vector2(plan.OriginX, plan.OriginZ)))
            throw new PersistenceException("Invalid loot origin coordinates");
        if (plan.ProtectedUntilUtc < plan.CreatedUtc || plan.ExpiresUtc < plan.ProtectedUntilUtc)
            throw new PersistenceException("Invalid loot protection/expiration window");
        if (plan.Items == null)
            throw new PersistenceException("Invalid loot item list");

        var seenIds = new HashSet<Guid>();
        var seenEntries = new HashSet<int>();
        for (int i = 0; i < plan.Items.Count; i++)
        {
            var item = plan.Items[i];
            if (item.LootId == Guid.Empty || !seenIds.Add(item.LootId))
                throw new PersistenceException("Invalid or duplicate loot ID");
            if (item.EntryIndex < 0 || !seenEntries.Add(item.EntryIndex))
                throw new PersistenceException("Invalid or duplicate loot entry index");
            if (!ItemCatalog.TryGet(item.ItemDefinitionId, out var def))
                throw new PersistenceException($"Unknown loot item definition: {item.ItemDefinitionId}");
            if (item.Quantity < 1 || item.Quantity > def.MaxStackSize)
                throw new PersistenceException($"Invalid loot quantity: {item.Quantity}");
            if (!WorldProtocol.IsFinite(item.PosX) || !WorldProtocol.IsFinite(item.PosZ) ||
                !map.Contains(new Vector2(item.PosX, item.PosZ)))
                throw new PersistenceException("Invalid loot item coordinates");
        }
    }

    private static WorldLootRecord ReadWorldLoot(SqliteDataReader r)
    {
        DateTime created = DateTime.Parse(r.GetString(11), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        string rawProt = r.IsDBNull(12) ? r.GetString(13) : r.GetString(12);
        DateTime protectedUntil = DateTime.Parse(rawProt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        DateTime expires = DateTime.Parse(r.GetString(13), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        string ownerName = string.IsNullOrEmpty(r.GetString(5)) ? "Traveler" : r.GetString(5);
        bool isPublic = string.Equals(r.GetString(14), "PUBLIC", StringComparison.Ordinal);
        return new WorldLootRecord(
            Guid.ParseExact(r.GetString(0), "N"),
            Guid.ParseExact(r.GetString(1), "N"),
            r.GetInt64(2),
            r.GetInt32(3),
            Guid.ParseExact(r.GetString(4), "N"),
            ownerName,
            r.GetString(6),
            r.GetInt32(7),
            r.GetString(8),
            (float)r.GetDouble(9),
            (float)r.GetDouble(10),
            created.Kind == DateTimeKind.Utc ? created : created.ToUniversalTime(),
            protectedUntil.Kind == DateTimeKind.Utc ? protectedUntil : protectedUntil.ToUniversalTime(),
            expires.Kind == DateTimeKind.Utc ? expires : expires.ToUniversalTime(),
            isPublic);
    }
}
