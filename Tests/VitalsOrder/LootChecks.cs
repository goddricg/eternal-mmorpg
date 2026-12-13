using System.Numerics;
using Eternal.Server.Loot;
using Eternal.Server.Persistence;
using Eternal.Shared;
using Microsoft.Data.Sqlite;

internal static class LootChecks
{
    private static void Check(bool ok, string msg)
    {
        if (!ok) throw new Exception("Loot assertion failed: " + msg);
    }

    private static void Reject<T>(Action action, string msg) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception($"Expected {typeof(T).Name}: {msg}");
    }

    public static void Run(SqlitePersistenceStore store, Guid account, Guid mainChar)
    {
        // 1. ItemDefinition & ItemCatalog validation
        ItemCatalog.ValidateAll();
        Check(ItemCatalog.All.Count == 2, "Only 2 prototype items");
        Check(ItemCatalog.TestMaterial001.Category == ItemCategory.Material && ItemCatalog.TestMaterial001.IsStackable, "Mat1 metadata");
        Check(ItemCatalog.TestMaterial002.Category == ItemCategory.Material && ItemCatalog.TestMaterial002.IsStackable, "Mat2 metadata");
        Check(!new ItemDefinition("bad id", "X", "D", ItemCategory.Material, true, 10, "icon").IsValid(out _), "Reject space in ID");
        Check(!new ItemDefinition("ValidId", "X", "D", ItemCategory.Material, false, 5, "icon").IsValid(out _), "Reject non-stackable MaxStackSize != 1");
        Check(!new ItemDefinition("ValidId", "X", "D", ItemCategory.Material, true, 0, "icon").IsValid(out _), "Reject zero MaxStackSize");
        Check(!new ItemDefinition("ValidId", "X", "", ItemCategory.Material, true, 10, "icon").IsValid(out _), "Reject empty description");

        // 2. LootTable & LootTableCatalog validation
        LootTableCatalog.ValidateAll();
        MonsterCatalog.ValidateAll();
        var table = LootTableCatalog.TestMonster001Loot;
        Check(table.Entries.Count == 2 && table.IndependentRolls, "TestMonster_001_Loot entries");
        Check(!new LootEntry(0, "UnknownItem", 5000, 1, 1).IsValid(out _), "Reject unknown item");
        Check(!new LootEntry(0, ItemCatalog.TestMaterial001Id, -1, 1, 1).IsValid(out _), "Reject negative drop rate");
        Check(!new LootEntry(0, ItemCatalog.TestMaterial001Id, 10001, 1, 1).IsValid(out _), "Reject >100% drop rate");
        Check(!new LootEntry(0, ItemCatalog.TestMaterial001Id, 5000, 0, 1).IsValid(out _), "Reject minQty 0");
        Check(!new LootEntry(0, ItemCatalog.TestMaterial001Id, 5000, 3, 2).IsValid(out _), "Reject minQty > maxQty");
        Check(!new LootTable("Dup", new[]
        {
            new LootEntry(0, ItemCatalog.TestMaterial001Id, 5000, 1, 1),
            new LootEntry(1, ItemCatalog.TestMaterial001Id, 5000, 1, 1)
        }).IsValid(out _), "Reject duplicate item in table");
        Console.WriteLine("PASS 007-E #1/#2 item & loot table validation");

        // 3. Probability boundaries 0% and 100%
        var boundaryTable = new LootTable("BoundaryTest", new[]
        {
            new LootEntry(0, ItemCatalog.TestMaterial001Id, 0, 1, 3),
            new LootEntry(1, ItemCatalog.TestMaterial002Id, 10000, 1, 1)
        });
        var boundaryResolver = new LootResolver(new LootOptions { Seed = 1337 });
        Check(boundaryResolver.ProtectionMs == 30000 && boundaryResolver.LifetimeMs == 45000, "Default 30s protect / 45s lifetime");
        for (int i = 0; i < 1000; i++)
        {
            var drops = boundaryResolver.RollEntries(boundaryTable);
            Check(drops.Count == 1 && drops[0].ItemDefinitionId == ItemCatalog.TestMaterial002Id && drops[0].Quantity == 1,
                "0% never drops, 100% always drops");
        }
        Console.WriteLine("PASS 007-E #3 probability boundaries 0%/100% (1000 trials) & default 30s/45s timings");

        // 4, 5, 6. Quantity bounds (1-3 & 1), Independent Rolls, Statistical Distribution (N=10,000)
        var statResolver = new LootResolver(new LootOptions { Seed = 20260705 });
        const int trials = 10000;
        int mat1Drops = 0, mat2Drops = 0, bothDrops = 0, only1 = 0, only2 = 0, noDrop = 0;
        int qty1 = 0, qty2 = 0, qty3 = 0;
        long mat1QtySum = 0;
        for (int i = 0; i < trials; i++)
        {
            var drops = statResolver.RollEntries(table);
            bool has1 = false, has2 = false;
            foreach (var d in drops)
            {
                if (d.ItemDefinitionId == ItemCatalog.TestMaterial001Id)
                {
                    has1 = true;
                    Check(d.Quantity >= 1 && d.Quantity <= 3, "Mat1 qty in [1,3]");
                    mat1QtySum += d.Quantity;
                    if (d.Quantity == 1) qty1++;
                    else if (d.Quantity == 2) qty2++;
                    else qty3++;
                }
                else if (d.ItemDefinitionId == ItemCatalog.TestMaterial002Id)
                {
                    has2 = true;
                    Check(d.Quantity == 1, "Mat2 qty == 1");
                }
                else throw new Exception("Unexpected item: " + d.ItemDefinitionId);
            }
            if (has1) mat1Drops++;
            if (has2) mat2Drops++;
            if (has1 && has2) bothDrops++;
            else if (has1) only1++;
            else if (has2) only2++;
            else noDrop++;
        }
        double rate1 = (double)mat1Drops / trials;
        double rate2 = (double)mat2Drops / trials;
        double rateBoth = (double)bothDrops / trials;
        double avgQty1 = (double)mat1QtySum / mat1Drops;
        Check(qty1 > 0 && qty2 > 0 && qty3 > 0, "Mat1 hits 1, 2, and 3");
        Check(bothDrops > 0 && only1 > 0 && only2 > 0 && noDrop > 0, "All 4 independent outcomes observed");
        Check(Math.Abs(rate1 - 0.80) < 0.02, $"Mat1 drop rate {rate1:P2} near 80%");
        Check(Math.Abs(rate2 - 0.25) < 0.02, $"Mat2 drop rate {rate2:P2} near 25%");
        Check(Math.Abs(rateBoth - 0.20) < 0.02, $"Joint drop rate {rateBoth:P2} near 20%");
        Check(Math.Abs(avgQty1 - 2.0) < 0.08, $"Mat1 avg qty {avgQty1:F3} near 2.0");
        Console.WriteLine($"PASS 007-E #4/#5/#6 stats N={trials}: mat1={rate1:P2} (avgQty={avgQty1:F2}), mat2={rate2:P2}, both={rateBoth:P2}, only1={only1}, only2={only2}, nodrop={noDrop}");

        // 10 & 11. Highest Effective Damage ownership + First-hit tie-break
        var acct2 = store.CreateAccount("loot_acct2", "unused", DateTime.UtcNow).AccountId;
        var charB = store.CreateCharacter(acct2, "LootCharB", "Map_B", 1, 1, 3, DateTime.UtcNow).CharacterId;
        var winnerHighest = LootResolver.SelectLootOwner(new[]
        {
            new DamageCredit(account, mainChar, 40),
            new DamageCredit(acct2, charB, 80)
        });
        Check(winnerHighest.CharacterId == charB && winnerHighest.AccountId == acct2, "Highest effective damage wins");
        var winnerTie = LootResolver.SelectLootOwner(new[]
        {
            new DamageCredit(acct2, charB, 60),
            new DamageCredit(account, mainChar, 60)
        });
        Check(winnerTie.CharacterId == charB, "First-hit order breaks ties");
        Console.WriteLine("PASS 007-E #10/#11 highest effective damage & first-hit tie-break unit checks");

        // 15, 16, 17, 23, and 30s-protect / 31-45s-public / 45s-expire pickup eligibility checks
        var now = DateTime.UtcNow;
        var mapB = Map.All["Map_B"];
        var run1 = Guid.NewGuid();
        var killWithDrops = new KillReward(run1, 1, account, mainChar, MonsterCatalog.TestMonster001Id, 100001, 1);
        var originalDropId = Guid.NewGuid();
        var originalPlan = new LootRollPlan(
            account, mainChar, "Tester", mapB.Id, 1.5f, 2.0f, now, now.AddSeconds(30), now.AddSeconds(45),
            new[] { new LootRollItem(originalDropId, 0, ItemCatalog.TestMaterial001Id, 3, 1.5f, 2.0f) });
        var credits = new[] { new DamageCredit(account, mainChar, 120) };

        // 23a. Trigger failure on world_loot rolls back EXP + reward_receipts + loot_outcomes atomically
        using var db = new SqliteConnection($"Data Source={store.DatabasePath}");
        db.Open();
        using var cmd = db.CreateCommand();
        long expBefore = store.FindCharacterStats(mainChar)!.Exp;
        cmd.CommandText = "CREATE TRIGGER fail_world_loot BEFORE INSERT ON world_loot BEGIN SELECT RAISE(ABORT,'loot_fixture'); END";
        cmd.ExecuteNonQuery();
        Reject<PersistenceException>(() => store.CommitKillSettlement(killWithDrops, credits, originalPlan), "Trigger must abort settlement");
        Check(store.FindCharacterStats(mainChar)!.Exp == expBefore, "EXP rolled back on loot insert failure");
        cmd.CommandText = $"SELECT COUNT(*) FROM loot_outcomes WHERE run_id='{run1:N}'";
        Check((long)cmd.ExecuteScalar()! == 0, "loot_outcomes rolled back");
        cmd.CommandText = $"SELECT COUNT(*) FROM reward_receipts WHERE run_id='{run1:N}'";
        Check((long)cmd.ExecuteScalar()! == 0, "reward_receipts rolled back");
        cmd.CommandText = "DROP TRIGGER fail_world_loot";
        cmd.ExecuteNonQuery();

        // 23b. Trigger failure on character_stats EXP rolls back loot_outcomes & world_loot atomically
        cmd.CommandText = "CREATE TRIGGER fail_exp_loot BEFORE UPDATE OF exp ON character_stats BEGIN SELECT RAISE(ABORT,'exp_fixture'); END";
        cmd.ExecuteNonQuery();
        Reject<PersistenceException>(() => store.CommitKillSettlement(killWithDrops, credits, originalPlan), "EXP trigger must abort settlement");
        cmd.CommandText = $"SELECT COUNT(*) FROM world_loot WHERE run_id='{run1:N}'";
        Check((long)cmd.ExecuteScalar()! == 0, "world_loot rolled back on EXP failure");
        cmd.CommandText = "DROP TRIGGER fail_exp_loot";
        cmd.ExecuteNonQuery();

        // 15. Commit once, then retry with a DIFFERENT simulated re-roll plan -> MUST return originalDropId (no re-roll!)
        var first = store.CommitKillSettlement(killWithDrops, credits, originalPlan);
        Check(first.LootRecorded && !first.LootDuplicate && first.SpawnedLoot.Count == 1 && first.SpawnedLoot[0].LootId == originalDropId,
            "First commit persists original loot");
        Check(!first.SpawnedLoot[0].IsPublic && first.SpawnedLoot[0].OwnerName == "Tester", "Owner name & protected window persisted");

        var tamperedRetryPlan = new LootRollPlan(
            account, mainChar, "Tester", mapB.Id, 1.5f, 2.0f, now, now.AddSeconds(30), now.AddSeconds(45),
            new[]
            {
                new LootRollItem(Guid.NewGuid(), 0, ItemCatalog.TestMaterial001Id, 1, 1.5f, 2.0f),
                new LootRollItem(Guid.NewGuid(), 1, ItemCatalog.TestMaterial002Id, 1, 1.8f, 2.0f)
            });
        var retry = store.CommitKillSettlement(killWithDrops, credits, tamperedRetryPlan);
        Check(retry.LootRecorded && retry.LootDuplicate && retry.SpawnedLoot.Count == 1 &&
              retry.SpawnedLoot[0].LootId == originalDropId && retry.SpawnedLoot[0].Quantity == 3,
            "Retry returns ORIGINAL persisted loot outcome without re-rolling");
        cmd.CommandText = $"SELECT COUNT(*) FROM world_loot WHERE run_id='{run1:N}' AND outcome_id=1";
        Check((long)cmd.ExecuteScalar()! == 1, "No duplicate world_loot rows on retry");

        // WorldLootManager timed eligibility checks: 0-30s owner only, 31-45s everyone, >= 45s expired
        var manager = new WorldLootManager();
        manager.AddCommittedLoot(first.SpawnedLoot);
        Check(manager.GetVisibleOnMap("Map_B", now.AddSeconds(10)).Count == 1, "Visible on Map_B");
        Check(manager.GetVisibleOnMap("Map_A", now.AddSeconds(10)).Count == 0, "Isolated from Map_A");
        Check(manager.CanPickup(originalDropId, mainChar, "Map_B", now.AddSeconds(10), out var elig1) && elig1 == LootPickupEligibility.Allowed,
            "Owner can pick up during 0-30s");
        Check(!manager.CanPickup(originalDropId, charB, "Map_B", now.AddSeconds(10), out var elig2) && elig2 == LootPickupEligibility.OwnerProtected,
            "Non-owner blocked during 0-30s");
        Check(!manager.CanPickup(originalDropId, mainChar, "Map_A", now.AddSeconds(10), out var eligWrong) && eligWrong == LootPickupEligibility.WrongMap,
            "Wrong map blocked");
        manager.StepLifecycle(now.AddSeconds(31), out var pubs, out var exps);
        Check(pubs != null && pubs.Count == 1 && pubs[0].Record.LootId == originalDropId && exps == null,
            "31s transition promotes to PUBLIC without expiring");
        Check(manager.CanPickup(originalDropId, charB, "Map_B", now.AddSeconds(31), out var elig3) && elig3 == LootPickupEligibility.Allowed,
            "Non-owner allowed during 31-45s PUBLIC window");
        Check(manager.CanPickup(originalDropId, mainChar, "Map_B", now.AddSeconds(44), out var elig4) && elig4 == LootPickupEligibility.Allowed,
            "Owner allowed during 31-45s PUBLIC window");
        manager.StepLifecycle(now.AddSeconds(45), out var pubs2, out var exps2);
        Check(pubs2 == null && exps2 != null && exps2.Count == 1 && manager.ActiveCount == 0,
            "45s transition expires cleanly");
        Console.WriteLine("PASS 007-E timed pickup eligibility: 0-30s owner protected, 31-45s public, 45s expired");

        // 16. No-drop idempotency (rolled_count = 0)
        var killNoDrop = new KillReward(run1, 2, account, mainChar, MonsterCatalog.TestMonster001Id, 100002, 1);
        var noDropPlan = new LootRollPlan(account, mainChar, "Tester", mapB.Id, 2.0f, -1.5f, now, now.AddSeconds(30), now.AddSeconds(45), Array.Empty<LootRollItem>());
        var noDropFirst = store.CommitKillSettlement(killNoDrop, credits, noDropPlan);
        Check(noDropFirst.LootRecorded && !noDropFirst.LootDuplicate && noDropFirst.SpawnedLoot.Count == 0, "No-drop committed");
        var noDropRetry = store.CommitKillSettlement(killNoDrop, credits, tamperedRetryPlan);
        Check(noDropRetry.LootRecorded && noDropRetry.LootDuplicate && noDropRetry.SpawnedLoot.Count == 0,
            "No-drop retry stays empty (no re-roll)");

        // 17. Restart identity safety, protection unlock & expiration preservation across restart
        var run2 = Guid.NewGuid();
        var restartKill = new KillReward(run2, 1, account, mainChar, MonsterCatalog.TestMonster001Id, 100001, 1);
        var expiringId = Guid.NewGuid();
        var soonProtect = now.AddSeconds(3);
        var soonExpires = now.AddSeconds(5);
        var restartPlan = new LootRollPlan(
            account, mainChar, "Tester", mapB.Id, 1.5f, 2.0f, now, soonProtect, soonExpires,
            new[] { new LootRollItem(expiringId, 0, ItemCatalog.TestMaterial002Id, 1, 1.5f, 2.0f) });
        var restartCommit = store.CommitKillSettlement(restartKill, credits, restartPlan);
        Check(!restartCommit.LootDuplicate && restartCommit.SpawnedLoot.Count == 1, "New server run GUID accepts outcome_id=1");
        // Hydrating at now + 1s keeps PROTECTED & original timestamps
        var loadedProt = store.LoadActiveWorldLoot(now.AddSeconds(1));
        var protItem = loadedProt.FirstOrDefault(x => x.LootId == expiringId);
        Check(protItem != null && !protItem.IsPublic && Math.Abs((protItem.ExpiresUtc - soonExpires).TotalMilliseconds) < 5.0,
            "Hydration preserves original protected_until_utc & expires_utc");
        // Hydrating at now + 3.5s promotes past-due protection to PUBLIC while preserving expires_utc
        var loadedPub = store.LoadActiveWorldLoot(now.AddSeconds(3.5));
        var pubItem = loadedPub.FirstOrDefault(x => x.LootId == expiringId);
        Check(pubItem != null && pubItem.IsPublic && Math.Abs((pubItem.ExpiresUtc - soonExpires).TotalMilliseconds) < 5.0,
            "Hydration promotes past-due protection to PUBLIC without extending expires_utc");
        // Hydrating at now + 6s marks expiringId EXPIRED and omits it!
        var loadedAfter = store.LoadActiveWorldLoot(now.AddSeconds(6));
        Check(loadedAfter.All(x => x.LootId != expiringId), "Past-due loot expires on restart hydration");
        cmd.CommandText = $"SELECT state FROM world_loot WHERE loot_id='{expiringId:N}'";
        Check((string)cmd.ExecuteScalar()! == "EXPIRED", "Expired loot state persisted as EXPIRED");
        Console.WriteLine("PASS 007-E #15/#16/#17/#23 atomic rollback, retry no-reroll, no-drop idempotency, restart protect/expiry preservation");

        // 24. Schema v4 -> v6 AND v5 -> v6 migration integrity on isolated fixture DBs
        string v4Path = Path.Combine(Path.GetTempPath(), $"eternal-v4-mig-{Guid.NewGuid():N}.db");
        string v5Path = Path.Combine(Path.GetTempPath(), $"eternal-v5-mig-{Guid.NewGuid():N}.db");
        try
        {
            store.BackupTo(v4Path);
            using (var v4Conn = new SqliteConnection($"Data Source={v4Path}"))
            {
                v4Conn.Open();
                using var v4Cmd = v4Conn.CreateCommand();
                v4Cmd.CommandText = """
                    DROP TABLE IF EXISTS loot_claims;
                    DROP TABLE IF EXISTS character_inventory;
                    DROP TABLE IF EXISTS character_inventory_meta;
                    DROP TABLE world_loot;
                    DROP TABLE loot_outcomes;
                    DELETE FROM schema_migrations WHERE version >= 5;
                    """;
                v4Cmd.ExecuteNonQuery();
            }
            var migrated4 = new SqlitePersistenceStore(v4Path);
            migrated4.InitializeAndMigrate();
            Check(migrated4.SchemaVersion >= 6, "Migrated v4 -> current");
            Check(migrated4.FindCharacterStats(mainChar) != null, "Existing character stats preserved across v4 -> v6");
            Check(migrated4.FindCharacterById(charB) != null, "Existing second account character preserved across v4 -> v6");

            // Genuine v5 fixture (simulating DB before owner_name/protected_until_utc/access_state columns existed)
            store.BackupTo(v5Path);
            using (var v5Conn = new SqliteConnection($"Data Source={v5Path}"))
            {
                v5Conn.Open();
                using var v5Cmd = v5Conn.CreateCommand();
                v5Cmd.CommandText = """
                    DROP TABLE IF EXISTS loot_claims;
                    DROP TABLE IF EXISTS character_inventory;
                    DROP TABLE IF EXISTS character_inventory_meta;
                    CREATE TABLE world_loot_v5 (
                        loot_id TEXT PRIMARY KEY,
                        run_id TEXT NOT NULL,
                        outcome_id INTEGER NOT NULL,
                        entry_index INTEGER NOT NULL,
                        owner_character_id TEXT NOT NULL REFERENCES characters(character_id),
                        item_definition_id TEXT NOT NULL,
                        quantity INTEGER NOT NULL CHECK(quantity > 0),
                        map_id TEXT NOT NULL,
                        pos_x REAL NOT NULL,
                        pos_z REAL NOT NULL,
                        state TEXT NOT NULL CHECK(state IN ('ACTIVE', 'EXPIRED')),
                        created_utc TEXT NOT NULL,
                        expires_utc TEXT NOT NULL,
                        UNIQUE(run_id, outcome_id, entry_index),
                        FOREIGN KEY(run_id, outcome_id) REFERENCES loot_outcomes(run_id, outcome_id)
                    );
                    INSERT INTO world_loot_v5
                    SELECT loot_id, run_id, outcome_id, entry_index, owner_character_id,
                           item_definition_id, quantity, map_id, pos_x, pos_z, state, created_utc, expires_utc
                    FROM world_loot;
                    DROP TABLE world_loot;
                    ALTER TABLE world_loot_v5 RENAME TO world_loot;
                    DELETE FROM schema_migrations WHERE version >= 6;
                    """;
                v5Cmd.ExecuteNonQuery();
            }
            var migrated5 = new SqlitePersistenceStore(v5Path);
            migrated5.InitializeAndMigrate();
            Check(migrated5.SchemaVersion >= 6, "Migrated v5 -> current");
            Check(migrated5.FindCharacterStats(mainChar) != null, "Existing character stats preserved across v5 -> v6");
            Console.WriteLine("PASS 007-E #24 v4 -> v6 & v5 -> v6 migration integrity");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            foreach (var p in new[] { v4Path, v5Path })
                foreach (var suffix in new[] { "", "-wal", "-shm" })
                    if (File.Exists(p + suffix)) File.Delete(p + suffix);
        }
    }
}
