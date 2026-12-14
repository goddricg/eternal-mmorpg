using System.Globalization;
using Eternal.Server.Inventory;
using Eternal.Server.Persistence;
using Eternal.Shared;
using Microsoft.Data.Sqlite;

internal static class InventoryChecks
{
    public static void Run(SqlitePersistenceStore store, Guid primaryAccountId, Guid primaryCharacterId)
    {
        CheckPlannerRules();
        CheckTransactionalClaimsAndOwnership(store, primaryAccountId, primaryCharacterId);
        CheckFindingA_RuntimeMissingAndDbAuth();
        CheckFindingB_DbContentionLinearization();
        CheckRestartClaimExclusionAndTriggerRollback();
        CheckV6ToV7MigrationPreservesExistingData();
        Console.WriteLine("PASS inventory planner, atomic loot claims, Finding A/B checks, trigger rollback, restart safety and v6->v7 migration");
    }

    private static void CheckPlannerRules()
    {
        var t0 = DateTime.UtcNow;
        var dummyChar = Guid.NewGuid();

        // #12: Merge into existing partial stacks (lowest SlotIndex first) before taking lowest empty slot.
        var existing = new List<InventorySlotRecord>
        {
            new InventorySlotRecord(dummyChar, 0, ItemCatalog.TestMaterial001Id, 95, Guid.NewGuid(), t0),
            new InventorySlotRecord(dummyChar, 2, ItemCatalog.TestMaterial001Id, 98, Guid.NewGuid(), t0),
        };
        var mergePlan = InventoryPlanner.PlanAdd(existing, 20, 5, ItemCatalog.TestMaterial001, 10);
        Require(mergePlan.Fits, "Expected stack merge plan to fit.");
        Require(mergePlan.NewRevision == 6, "Expected revision increment 5 -> 6.");
        Require(mergePlan.Mutations.Count == 3, $"Expected 3 mutations (slot 0 merge +4, slot 2 merge +1, slot 1 insert +5), got {mergePlan.Mutations.Count}.");
        Require(!mergePlan.Mutations[0].IsInsert && mergePlan.Mutations[0].SlotIndex == 0 && mergePlan.Mutations[0].NewQuantity == 99, "Expected slot 0 merged to 99.");
        Require(!mergePlan.Mutations[1].IsInsert && mergePlan.Mutations[1].SlotIndex == 2 && mergePlan.Mutations[1].NewQuantity == 99, "Expected slot 2 merged to 99.");
        Require(mergePlan.Mutations[2].IsInsert && mergePlan.Mutations[2].SlotIndex == 1 && mergePlan.Mutations[2].NewQuantity == 5, "Expected slot 1 (lowest empty) allocated with 5.");

        // #13: Overflow > MaxStackSize (99) allocates additional stack slot cleanly.
        var overflowExisting = new List<InventorySlotRecord>
        {
            new InventorySlotRecord(dummyChar, 0, ItemCatalog.TestMaterial002Id, 98, Guid.NewGuid(), t0),
        };
        var overflowPlan = InventoryPlanner.PlanAdd(overflowExisting, 20, 1, ItemCatalog.TestMaterial002, 5);
        Require(overflowPlan.Fits && overflowPlan.Mutations.Count == 2, "Expected overflow across 2 slots.");
        Require(overflowPlan.Mutations[0].SlotIndex == 0 && overflowPlan.Mutations[0].NewQuantity == 99, "Slot 0 capped at MaxStackSize 99.");
        Require(overflowPlan.Mutations[1].SlotIndex == 1 && overflowPlan.Mutations[1].IsInsert && overflowPlan.Mutations[1].NewQuantity == 4, "Remainder 4 placed in slot 1.");

        // #14: Non-stackable (MaxStackSize == 1) allocates separate empty slots and never merges.
        var swordDef = new ItemDefinition(
            "TestWeapon_001", "TestWeapon_001", "Provisional non-stackable test blade.",
            ItemCategory.Weapon, isStackable: false, maxStackSize: 1, iconReference: "procedural_sword_test");
        Require(swordDef.IsValid(out _), "Generic non-stackable item definition must be valid.");
        var swordExisting = new List<InventorySlotRecord>
        {
            new InventorySlotRecord(dummyChar, 0, swordDef.ItemDefinitionId, 1, Guid.NewGuid(), t0),
        };
        var swordPlan = InventoryPlanner.PlanAdd(swordExisting, 20, 2, swordDef, 2);
        Require(swordPlan.Fits && swordPlan.Mutations.Count == 2, "Expected 2 distinct slot allocations for qty 2 non-stackable.");
        Require(swordPlan.Mutations[0].IsInsert && swordPlan.Mutations[0].SlotIndex == 1 && swordPlan.Mutations[0].NewQuantity == 1, "Expected slot 1 qty 1.");
        Require(swordPlan.Mutations[1].IsInsert && swordPlan.Mutations[1].SlotIndex == 2 && swordPlan.Mutations[1].NewQuantity == 1, "Expected slot 2 qty 1.");
        Require(swordPlan.Mutations[0].ItemInstanceId != swordPlan.Mutations[1].ItemInstanceId, "Each non-stackable slot must get distinct ItemInstanceId.");

        // #15: Strict All-or-Nothing when capacity cannot accommodate full quantity.
        var fullSlots = new List<InventorySlotRecord>
        {
            new InventorySlotRecord(dummyChar, 0, ItemCatalog.TestMaterial001Id, 98, Guid.NewGuid(), t0),
            new InventorySlotRecord(dummyChar, 1, ItemCatalog.TestMaterial002Id, 99, Guid.NewGuid(), t0),
        };
        var fullPlan = InventoryPlanner.PlanAdd(fullSlots, 2, 7, ItemCatalog.TestMaterial001, 5);
        Require(!fullPlan.Fits, "Expected INV_FULL when 1 room + 0 empty slots cannot fit 5.");
        Require(fullPlan.Mutations.Count == 0 && fullPlan.NewRevision == 7, "Failed plan must emit zero mutations and preserve revision.");
    }

    private static void CheckTransactionalClaimsAndOwnership(SqlitePersistenceStore store, Guid accountIdA, Guid charIdA)
    {
        var now = DateTime.UtcNow;
        var initialInv = store.LoadCharacterInventory(charIdA);
        Require(initialInv.Capacity == InventoryConstants.DefaultCapacity, $"Expected default 20 slots, got {initialInv.Capacity}.");
        Require(initialInv.Revision == 0 && initialInv.Slots.Count == 0, "Expected empty rev 0 initial inventory.");

        var accountB = store.CreateAccount("inv_fixture_b", "unused", now);
        var charB = store.CreateCharacter(accountB.AccountId, "InvTesterB", "Map_B", 2, 2, 3, now).CharacterId;
        var invB0 = store.LoadCharacterInventory(charB);
        Require(invB0.Capacity == InventoryConstants.DefaultCapacity && invB0.Revision == 0 && invB0.Slots.Count == 0, "New character inventory not initialized cleanly.");

        var runId = Guid.NewGuid();
        var loot1 = Guid.NewGuid();
        var loot2 = Guid.NewGuid();
        var loot3 = Guid.NewGuid();

        var plan = new LootRollPlan(
            accountIdA, charIdA, "Tester", "Map_B", 2f, 2f,
            now, now.AddSeconds(30), now.AddSeconds(45),
            new[]
            {
                new LootRollItem(loot1, 0, ItemCatalog.TestMaterial001Id, 3, 2.0f, 2.2f),
                new LootRollItem(loot2, 1, ItemCatalog.TestMaterial002Id, 1, 2.2f, 2.0f),
                new LootRollItem(loot3, 2, ItemCatalog.TestMaterial001Id, 2, 2.4f, 2.2f),
            });
        var reward = new KillReward(runId, 9001, accountIdA, charIdA, MonsterCatalog.TestMonster001Id, 100001, 1);
        var settlement = store.CommitKillSettlement(reward, new[] { new DamageCredit(accountIdA, charIdA, 120) }, plan);
        Require(settlement.LootRecorded && settlement.SpawnedLoot.Count == 3, "Expected 3 seeded loot rows.");

        const float range = InventoryConstants.PickupRange + 0.002f;

        // Unauthorized character ownership mismatch
        var unauth = store.CommitLootClaim(loot1, "req-u", accountB.AccountId, charIdA, "Map_B", 2.0f, 2.2f, range, true, () => now.AddSeconds(1));
        Require(unauth.Status == LootClaimStatus.Unauthorized, "Wrong account must receive Unauthorized.");

        // Wrong map rejection
        var wrongMap = store.CommitLootClaim(loot1, "req-m", accountIdA, charIdA, "Map_A", 2.0f, 2.2f, range, true, () => now.AddSeconds(1));
        Require(wrongMap.Status == LootClaimStatus.WrongMap, "Wrong map must receive WrongMap.");

        // Non-owner blocked during 30s protection
        var protectedRes = store.CommitLootClaim(loot1, "req-p", accountB.AccountId, charB, "Map_B", 2.0f, 2.2f, range, true, () => now.AddSeconds(10));
        Require(protectedRes.Status == LootClaimStatus.OwnerProtected, "Non-owner during 30s window must receive OwnerProtected.");

        // Valid owner claim
        var ok1 = store.CommitLootClaim(loot1, "req-ok-1", accountIdA, charIdA, "Map_B", 2.0f, 2.2f, range, true, () => now.AddSeconds(5));
        Require(ok1.Status == LootClaimStatus.Ok && !ok1.IsDuplicateReplay && ok1.GrantedQuantity == 3 && ok1.ResultingRevision == 1,
            "Expected clean owner claim ok1.");

        // Idempotent replay with exact same lootId + requestId + claimer
        var replay = store.CommitLootClaim(loot1, "req-ok-1", accountIdA, charIdA, "Map_B", 2.0f, 2.2f, range, true, () => now.AddSeconds(6));
        Require(replay.Status == LootClaimStatus.Ok && replay.IsDuplicateReplay && replay.Mutations.Count == 0,
            "Exact same requestId replay must return idempotent success with zero new mutations.");
        var invAAfter = store.LoadCharacterInventory(charIdA);
        Require(invAAfter.Revision == 1 && invAAfter.Slots.Count == 1 && invAAfter.Slots[0].Quantity == 3,
            "Replay must never duplicate item quantity or bump revision twice.");

        // Duplicate claim attempt with different requestId / claimer
        var dupSelf = store.CommitLootClaim(loot1, "req-ok-2", accountIdA, charIdA, "Map_B", 2.0f, 2.2f, range, true, () => now.AddSeconds(7));
        Require(dupSelf.Status == LootClaimStatus.AlreadyClaimed, "Second requestId on claimed loot must reject AlreadyClaimed.");
        var dupOther = store.CommitLootClaim(loot1, "req-other", accountB.AccountId, charB, "Map_B", 2.0f, 2.2f, range, true, () => now.AddSeconds(32));
        Require(dupOther.Status == LootClaimStatus.AlreadyClaimed, "Public window must not allow re-claiming claimed loot.");

        // Public pickup window (31-45s) succeeds for non-owner B
        var pubClaim = store.CommitLootClaim(loot2, "req-pub-b", accountB.AccountId, charB, "Map_B", 2.2f, 2.0f, range, true, () => now.AddSeconds(31));
        Require(pubClaim.Status == LootClaimStatus.Ok && pubClaim.GrantedQuantity == 1 && pubClaim.ResultingRevision == 1,
            "Non-owner claim during 31-45s public window should succeed.");

        // Expiration before claim at >=45s transitions loot to EXPIRED without granting item
        var expClaim = store.CommitLootClaim(loot3, "req-exp", accountIdA, charIdA, "Map_B", 2.4f, 2.2f, range, true, () => now.AddSeconds(46));
        Require(expClaim.Status == LootClaimStatus.Expired, "Claim at/after 45s must fail with Expired.");
        var invACheck = store.LoadCharacterInventory(charIdA);
        Require(invACheck.Revision == 1 && invACheck.Slots.Count == 1 && invACheck.Slots[0].Quantity == 3,
            "Expired claim must not alter inventory.");

        // Generic non-stackable item persisted through CommitLootClaim allocates 2 separate slots cleanly
        var accountNs = store.CreateAccount("inv_fixture_ns", "unused", now);
        var charNs = store.CreateCharacter(accountNs.AccountId, "NonStack", "Map_B", 1, 1, 3, now).CharacterId;
        var nsLoot1 = Guid.NewGuid();
        var nsLoot2 = Guid.NewGuid();
        var nsPlan = new LootRollPlan(
            accountNs.AccountId, charNs, "NonStack", "Map_B", 1f, 1f,
            now, now.AddSeconds(30), now.AddSeconds(45),
            new[]
            {
                new LootRollItem(nsLoot1, 0, ItemCatalog.TestMaterial002Id, 1, 1.0f, 1.0f),
                new LootRollItem(nsLoot2, 1, ItemCatalog.TestMaterial002Id, 1, 1.1f, 1.0f),
            });
        store.CommitKillSettlement(new KillReward(runId, 9003, accountNs.AccountId, charNs, MonsterCatalog.TestMonster001Id, 100003, 1),
            new[] { new DamageCredit(accountNs.AccountId, charNs, 120) }, nsPlan);
        var nonStackDef = new ItemDefinition(
            ItemCatalog.TestMaterial002Id, "TestWeapon_001", "Non-stackable prototype test blade.",
            ItemCategory.Weapon, isStackable: false, maxStackSize: 1, iconReference: "procedural_sword_test");
        Func<string, ItemDefinition?> nsResolver = id =>
            string.Equals(id, ItemCatalog.TestMaterial002Id, StringComparison.Ordinal)
                ? nonStackDef
                : (ItemCatalog.TryGet(id, out var d) ? d : null);
        Require(store.CommitLootClaim(nsLoot1, "req-ns1", accountNs.AccountId, charNs, "Map_B", 1.0f, 1.0f, range, true, () => now.AddSeconds(2), nsResolver).Status == LootClaimStatus.Ok,
            "First non-stackable claim should succeed.");
        Require(store.CommitLootClaim(nsLoot2, "req-ns2", accountNs.AccountId, charNs, "Map_B", 1.1f, 1.0f, range, true, () => now.AddSeconds(3), nsResolver).Status == LootClaimStatus.Ok,
            "Second non-stackable claim should succeed.");
        var invNs = store.LoadCharacterInventory(charNs);
        Require(invNs.Slots.Count == 2 && invNs.Slots[0].Quantity == 1 && invNs.Slots[1].Quantity == 1 &&
                invNs.Slots[0].ItemInstanceId != invNs.Slots[1].ItemInstanceId,
            "Persisted non-stackable slots must remain unmerged with distinct ItemInstanceId.");

        // DB All-or-Nothing INV_FULL on character C capped to 1 slot
        var accountC = store.CreateAccount("inv_fixture_c", "unused", now);
        var charC = store.CreateCharacter(accountC.AccountId, "InvFullC", "Map_B", 1, 1, 3, now).CharacterId;
        store.SetCharacterInventoryCapacity(charC, 1);
        var fullLoot1 = Guid.NewGuid();
        var fullLoot2 = Guid.NewGuid();
        var fullPlan = new LootRollPlan(
            accountC.AccountId, charC, "InvFullC", "Map_B", 1f, 1f,
            now, now.AddSeconds(30), now.AddSeconds(45),
            new[]
            {
                new LootRollItem(fullLoot1, 0, ItemCatalog.TestMaterial001Id, 3, 1.0f, 1.0f),
                new LootRollItem(fullLoot2, 1, ItemCatalog.TestMaterial002Id, 1, 1.2f, 1.0f),
            });
        store.CommitKillSettlement(new KillReward(runId, 9002, accountC.AccountId, charC, MonsterCatalog.TestMonster001Id, 100002, 1),
            new[] { new DamageCredit(accountC.AccountId, charC, 120) }, fullPlan);
        var fill1 = store.CommitLootClaim(fullLoot1, "req-f1", accountC.AccountId, charC, "Map_B", 1.0f, 1.0f, range, true, () => now.AddSeconds(2));
        Require(fill1.Status == LootClaimStatus.Ok, "Filling slot 0 with TestMaterial_001 x3 should succeed.");
        var fail2 = store.CommitLootClaim(fullLoot2, "req-f2", accountC.AccountId, charC, "Map_B", 1.2f, 1.0f, range, true, () => now.AddSeconds(3));
        Require(fail2.Status == LootClaimStatus.InventoryFull, "Adding distinct item when 0 empty slots remain must reject InventoryFull.");
        var invC = store.LoadCharacterInventory(charC);
        Require(invC.Revision == 1 && invC.Slots.Count == 1 && invC.Slots[0].Quantity == 3,
            "All-or-nothing INV_FULL rejection must keep slot 0 unchanged.");
        Require(store.LoadActiveWorldLoot(now.AddSeconds(4)).Any(l => l.LootId == fullLoot2),
            "All-or-nothing INV_FULL rejection must leave ground loot ACTIVE.");
    }

    private static void CheckRestartClaimExclusionAndTriggerRollback()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"eternal-inv-rollback-{Guid.NewGuid():N}.db");
        try
        {
            var store = new SqlitePersistenceStore(dbPath);
            store.InitializeAndMigrate();
            var now = DateTime.UtcNow;
            var acc = store.CreateAccount("rb_user", "unused", now);
            var ch = store.CreateCharacter(acc.AccountId, "RbHero", "Map_B", 0, 0, 3, now).CharacterId;

            var lootClaimed = Guid.NewGuid();
            var lootExpired = Guid.NewGuid();
            var lootActive = Guid.NewGuid();
            var plan = new LootRollPlan(
                acc.AccountId, ch, "RbHero", "Map_B", 0f, 0f,
                now, now.AddSeconds(30), now.AddSeconds(45),
                new[]
                {
                    new LootRollItem(lootClaimed, 0, ItemCatalog.TestMaterial001Id, 2, 0f, 0.2f),
                    new LootRollItem(lootExpired, 1, ItemCatalog.TestMaterial002Id, 1, 0.2f, 0f),
                    new LootRollItem(lootActive, 2, ItemCatalog.TestMaterial001Id, 3, -0.2f, 0f),
                });
            store.CommitKillSettlement(new KillReward(Guid.NewGuid(), 101, acc.AccountId, ch, MonsterCatalog.TestMonster001Id, 100001, 1),
                new[] { new DamageCredit(acc.AccountId, ch, 120) }, plan);

            const float range = InventoryConstants.PickupRange + 0.002f;

            // Claim lootClaimed and mark lootExpired expired -> simulate restart -> #22 only lootActive rehydrates
            Require(store.CommitLootClaim(lootClaimed, "rb-1", acc.AccountId, ch, "Map_B", 0f, 0.2f, range, true, () => now.AddSeconds(2)).Status == LootClaimStatus.Ok,
                "Expected lootClaimed claim ok.");
            Require(store.MarkWorldLootExpired(new[] { lootExpired }) == 1, "Expected 1 expired loot row.");

            var restarted = new SqlitePersistenceStore(dbPath);
            restarted.InitializeAndMigrate();
            var activeAfterRestart = restarted.LoadActiveWorldLoot(now.AddSeconds(5));
            Require(activeAfterRestart.Count == 1 && activeAfterRestart[0].LootId == lootActive,
                $"#22 Restart must not rehydrate CLAIMED or EXPIRED loot (got {activeAfterRestart.Count}).");
            var invRestart = restarted.LoadCharacterInventory(ch);
            Require(invRestart.Revision == 1 && invRestart.Slots.Count == 1 && invRestart.Slots[0].Quantity == 2,
                "Restart must preserve claimed inventory items.");

            // #20A: Inject failure on loot_claims insert AFTER world_loot UPDATE -> entire TX must roll back
            using (var faultConn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath, Pooling = false }.ToString()))
            {
                faultConn.Open();
                using var trig = faultConn.CreateCommand();
                trig.CommandText = """
                    CREATE TRIGGER trg_test_fail_claim
                    BEFORE INSERT ON loot_claims
                    BEGIN
                        SELECT RAISE(ABORT, 'injected_loot_claim_failure');
                    END;
                    """;
                trig.ExecuteNonQuery();
            }

            bool threwClaimFault = false;
            try
            {
                restarted.CommitLootClaim(lootActive, "rb-fail-1", acc.AccountId, ch, "Map_B", -0.2f, 0f, range, true, () => now.AddSeconds(6));
            }
            catch (PersistenceException)
            {
                threwClaimFault = true;
            }
            Require(threwClaimFault, "Injected trigger fault on loot_claims must throw PersistenceException.");
            Require(restarted.LoadCharacterInventory(ch).Revision == 1 && restarted.LoadCharacterInventory(ch).Slots.Count == 1,
                "Rolled-back claim must keep inventory unchanged.");
            Require(restarted.LoadActiveWorldLoot(now.AddSeconds(7)).Any(l => l.LootId == lootActive),
                "Rolled-back claim must restore world_loot back to ACTIVE.");

            // #20B: Drop trigger 1, inject failure on final meta revision UPDATE (after claims + slots!) -> full rollback
            using (var faultConn2 = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath, Pooling = false }.ToString()))
            {
                faultConn2.Open();
                using var cmd = faultConn2.CreateCommand();
                cmd.CommandText = """
                    DROP TRIGGER trg_test_fail_claim;
                    CREATE TRIGGER trg_test_fail_meta
                    BEFORE UPDATE ON character_inventory_meta
                    BEGIN
                        SELECT RAISE(ABORT, 'injected_meta_revision_failure');
                    END;
                    """;
                cmd.ExecuteNonQuery();
            }

            bool threwMetaFault = false;
            try
            {
                restarted.CommitLootClaim(lootActive, "rb-fail-2", acc.AccountId, ch, "Map_B", -0.2f, 0f, range, true, () => now.AddSeconds(8));
            }
            catch (PersistenceException)
            {
                threwMetaFault = true;
            }
            Require(threwMetaFault, "Injected trigger fault on character_inventory_meta must throw PersistenceException.");
            var invAfterMetaRollback = restarted.LoadCharacterInventory(ch);
            Require(invAfterMetaRollback.Revision == 1 && invAfterMetaRollback.Slots.Count == 1 && invAfterMetaRollback.Slots[0].Quantity == 2,
                "Rolled-back meta failure must revert slot inserts/merges too.");
            Require(restarted.LoadActiveWorldLoot(now.AddSeconds(9)).Any(l => l.LootId == lootActive),
                "Rolled-back meta failure must keep world_loot ACTIVE.");

            using (var cleanConn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath, Pooling = false }.ToString()))
            {
                cleanConn.Open();
                using var cmd = cleanConn.CreateCommand();
                cmd.CommandText = "DROP TRIGGER trg_test_fail_meta;";
                cmd.ExecuteNonQuery();
            }

            // Retry after clearing DB fault succeeds atomically
            var recovered = restarted.CommitLootClaim(lootActive, "rb-fail-2", acc.AccountId, ch, "Map_B", -0.2f, 0f, range, true, () => now.AddSeconds(10));
            Require(recovered.Status == LootClaimStatus.Ok && recovered.ResultingRevision == 2, "Recovery claim after trigger removal must succeed.");
            Require(restarted.LoadCharacterInventory(ch).Slots[0].Quantity == 5, "Merged stack after recovery claim must equal 2 + 3 = 5.");
        }
        finally
        {
            CleanupDbFiles(dbPath);
        }
    }

    private static void CheckV6ToV7MigrationPreservesExistingData()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"eternal-v6-to-v7-{Guid.NewGuid():N}.db");
        try
        {
            // Seed full realistic state first, then faithfully shape DB to exact v6 schema/constraints.
            var seedStore = new SqlitePersistenceStore(dbPath);
            seedStore.InitializeAndMigrate();
            var now = DateTime.UtcNow;
            var acc = seedStore.CreateAccount("mig_account", "hashed_pw", now);
            var ch = seedStore.CreateCharacter(acc.AccountId, "MigHero", "Map_B", 1.5f, -0.5f, 3, now).CharacterId;
            seedStore.SaveCharacterStats(new CharacterStatsRecord(ch, "Villager", 2, 110, 8, 6, 7, 5, 6, 5, 165, 66, now));

            var lootActive = Guid.NewGuid();
            var lootExpired = Guid.NewGuid();
            var plan = new LootRollPlan(
                acc.AccountId, ch, "MigHero", "Map_B", 1.5f, -0.5f,
                now, now.AddSeconds(30), now.AddSeconds(45),
                new[]
                {
                    new LootRollItem(lootActive, 0, ItemCatalog.TestMaterial001Id, 3, 1.5f, -0.4f),
                    new LootRollItem(lootExpired, 1, ItemCatalog.TestMaterial002Id, 1, 1.6f, -0.5f),
                });
            seedStore.CommitKillSettlement(new KillReward(Guid.NewGuid(), 777, acc.AccountId, ch, MonsterCatalog.TestMonster001Id, 100001, 1),
                new[] { new DamageCredit(acc.AccountId, ch, 120) }, plan);
            seedStore.MarkWorldLootExpired(new[] { lootExpired });
            var expectedStats = seedStore.FindCharacterStats(ch)!;
            SqliteConnection.ClearAllPools();

            using (var v6Conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath, Pooling = false }.ToString()))
            {
                v6Conn.Open();
                using var cmd = v6Conn.CreateCommand();
                cmd.CommandText = """
                    DROP TABLE loot_claims;
                    DROP TABLE character_inventory;
                    DROP TABLE character_inventory_meta;
                    CREATE TABLE world_loot_v6 (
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
                        owner_name TEXT NOT NULL DEFAULT '',
                        protected_until_utc TEXT NULL,
                        access_state TEXT NOT NULL DEFAULT 'PROTECTED',
                        UNIQUE(run_id, outcome_id, entry_index),
                        FOREIGN KEY(run_id, outcome_id) REFERENCES loot_outcomes(run_id, outcome_id)
                    );
                    INSERT INTO world_loot_v6
                    SELECT loot_id, run_id, outcome_id, entry_index, owner_character_id, item_definition_id,
                           quantity, map_id, pos_x, pos_z, state, created_utc, expires_utc,
                           owner_name, protected_until_utc, access_state
                    FROM world_loot;
                    DROP TABLE world_loot;
                    ALTER TABLE world_loot_v6 RENAME TO world_loot;
                    CREATE INDEX idx_world_loot_active_owner_map ON world_loot(state, owner_character_id, map_id);
                    CREATE INDEX idx_world_loot_active_map ON world_loot(state, map_id);
                    DELETE FROM schema_migrations WHERE version >= 7;
                    """;
                cmd.ExecuteNonQuery();
            }

            // Now migrate v6 -> v7 cleanly and verify ALL prior data + backfill survived.
            var migrated = new SqlitePersistenceStore(dbPath, defaultInventoryCapacity: 20);
            migrated.InitializeAndMigrate();
            Require(migrated.SchemaVersion == 7, $"Expected migrated SchemaVersion 7, got {migrated.SchemaVersion}.");

            var gotAcc = migrated.FindAccountByUsername("mig_account");
            var gotChar = migrated.FindCharacterById(ch);
            var gotStats = migrated.FindCharacterStats(ch);
            Require(gotAcc != null && gotAcc.AccountId == acc.AccountId, "v6->v7 lost existing account.");
            Require(gotChar != null && gotChar.MapId == "Map_B" && Math.Abs(gotChar.PosX - 1.5f) < 0.01f, "v6->v7 lost existing character.");
            Require(gotStats != null && gotStats.Level == expectedStats.Level && gotStats.Exp == expectedStats.Exp && gotStats.CurrentHp == expectedStats.CurrentHp,
                "v6->v7 lost stats/EXP.");

            var backfilledInv = migrated.LoadCharacterInventory(ch);
            Require(backfilledInv.Capacity == 20 && backfilledInv.Revision == 0 && backfilledInv.Slots.Count == 0,
                "v6->v7 must backfill existing character inventory metadata cleanly.");

            var active = migrated.LoadActiveWorldLoot(now.AddSeconds(3));
            Require(active.Count == 1 && active[0].LootId == lootActive, "v6->v7 must preserve active world_loot and keep expired inactive.");

            // Claim the migrated v6 active loot to verify 'CLAIMED' CHECK constraint was upgraded cleanly!
            var postMigClaim = migrated.CommitLootClaim(lootActive, "mig-claim-1", acc.AccountId, ch, "Map_B", 1.5f, -0.4f, InventoryConstants.PickupRange + 0.002f, true, () => now.AddSeconds(4));
            Require(postMigClaim.Status == LootClaimStatus.Ok && postMigClaim.ResultingRevision == 1,
                "Post-migration claim on pre-existing v6 loot must transition to CLAIMED smoothly.");
            Require(migrated.LoadCharacterInventory(ch).Slots[0].Quantity == 3, "Expected migrated loot item in inventory.");
        }
        finally
        {
            CleanupDbFiles(dbPath);
        }
    }

    private static void CheckFindingA_RuntimeMissingAndDbAuth()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"eternal-inv-finda-{Guid.NewGuid():N}.db");
        try
        {
            var store = new SqlitePersistenceStore(dbPath);
            store.InitializeAndMigrate();
            var now = DateTime.UtcNow;
            var acc = store.CreateAccount("find_a_u", "unused", now);
            var ch = store.CreateCharacter(acc.AccountId, "FindAHero", "Map_B", 2f, 2f, 3, now).CharacterId;
            var lootA = Guid.NewGuid();
            var lootExp = Guid.NewGuid();
            var plan = new LootRollPlan(
                acc.AccountId, ch, "FindAHero", "Map_B", 2f, 2f,
                now, now.AddSeconds(30), now.AddSeconds(45),
                new[]
                {
                    new LootRollItem(lootA, 0, ItemCatalog.TestMaterial001Id, 2, 2.0f, 2.2f),
                    new LootRollItem(lootExp, 1, ItemCatalog.TestMaterial002Id, 1, 2.1f, 2.2f),
                });
            store.CommitKillSettlement(new KillReward(Guid.NewGuid(), 201, acc.AccountId, ch, MonsterCatalog.TestMonster001Id, 100001, 1),
                new[] { new DamageCredit(acc.AccountId, ch, 120) }, plan);
            store.MarkWorldLootExpired(new[] { lootExp });

            const float range = InventoryConstants.PickupRange + 0.002f;

            // Untracked ACTIVE row cannot be claimed through TryReplayLootClaim (returns NotFound)
            var activeReplay = store.TryReplayLootClaim(lootA, "r-untracked", acc.AccountId, ch);
            Require(activeReplay.Status == LootClaimStatus.NotFound, "TryReplayLootClaim must refuse claiming ACTIVE rows.");
            var expReplay = store.TryReplayLootClaim(lootExp, "r-exp", acc.AccountId, ch);
            Require(expReplay.Status == LootClaimStatus.Expired, "TryReplayLootClaim must report Expired for EXPIRED rows.");

            // CommitLootClaim directly validates Euclidean distance against DB pos_x/pos_z
            var tooFar = store.CommitLootClaim(lootA, "r-far", acc.AccountId, ch, "Map_B", 3.90f, 2.2f, range, true, () => now.AddSeconds(1));
            Require(tooFar.Status == LootClaimStatus.OutOfRange, "DB CommitLootClaim must reject >1.802u distance.");

            // Dead player check (both claimerIsAlive=false and persisted current_hp=0)
            var deadFlag = store.CommitLootClaim(lootA, "r-dead1", acc.AccountId, ch, "Map_B", 2.0f, 2.2f, range, false, () => now.AddSeconds(1));
            Require(deadFlag.Status == LootClaimStatus.Dead, "CommitLootClaim must reject claimerIsAlive=false.");
            store.SaveCharacterStats(new CharacterStatsRecord(ch, "villager", 1, 0, 5, 5, 5, 5, 5, 5, 0, 60, now.AddSeconds(2)));
            var deadDb = store.CommitLootClaim(lootA, "r-dead2", acc.AccountId, ch, "Map_B", 2.0f, 2.2f, range, true, () => now.AddSeconds(2));
            Require(deadDb.Status == LootClaimStatus.Dead, "CommitLootClaim must reject persisted current_hp == 0.");

            // Revive to full HP and succeed within range
            store.SaveCharacterStats(new CharacterStatsRecord(ch, "villager", 1, 0, 5, 5, 5, 5, 5, 5, 150, 60, now.AddSeconds(3)));
            var ok = store.CommitLootClaim(lootA, "r-ok-a", acc.AccountId, ch, "Map_B", 3.79f, 2.2f, range, true, () => now.AddSeconds(3));
            Require(ok.Status == LootClaimStatus.Ok && ok.ResultingRevision == 1, "Alive owner within 1.8u must succeed.");

            // Replay matches durable receipt cleanly; mismatch returns AlreadyClaimed
            var okReplay = store.TryReplayLootClaim(lootA, "r-ok-a", acc.AccountId, ch);
            Require(okReplay.Status == LootClaimStatus.Ok && okReplay.IsDuplicateReplay && okReplay.GrantedQuantity == 2,
                "TryReplayLootClaim must replay committed receipt.");
            var badReplay = store.TryReplayLootClaim(lootA, "r-wrong-req", acc.AccountId, ch);
            Require(badReplay.Status == LootClaimStatus.AlreadyClaimed, "TryReplayLootClaim must reject mismatched requestId.");
        }
        finally
        {
            CleanupDbFiles(dbPath);
        }
    }

    private static void CheckFindingB_DbContentionLinearization()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"eternal-inv-findb-{Guid.NewGuid():N}.db");
        try
        {
            var store = new SqlitePersistenceStore(dbPath);
            store.InitializeAndMigrate();
            var t0 = DateTime.UtcNow;
            var accA = store.CreateAccount("find_b_a", "unused", t0);
            var charA = store.CreateCharacter(accA.AccountId, "FindBA", "Map_B", 0f, 0f, 3, t0).CharacterId;
            var accB = store.CreateAccount("find_b_b", "unused", t0);
            var charB = store.CreateCharacter(accB.AccountId, "FindBB", "Map_B", 0f, 0f, 3, t0).CharacterId;
            const float range = InventoryConstants.PickupRange + 0.002f;

            // Boundary equality checks: exact 30s (protectedUntil == nowUtc -> public OK), exact 45s (expires == nowUtc -> Expired)
            var lootEqProt = Guid.NewGuid();
            var lootEq45 = Guid.NewGuid();
            var eqPlan = new LootRollPlan(
                accA.AccountId, charA, "FindBA", "Map_B", 0f, 0f,
                t0, t0.AddSeconds(30), t0.AddSeconds(45),
                new[]
                {
                    new LootRollItem(lootEqProt, 0, ItemCatalog.TestMaterial001Id, 1, 0f, 0f),
                    new LootRollItem(lootEq45, 1, ItemCatalog.TestMaterial002Id, 1, 0f, 0f),
                });
            store.CommitKillSettlement(new KillReward(Guid.NewGuid(), 301, accA.AccountId, charA, MonsterCatalog.TestMonster001Id, 100001, 1),
                new[] { new DamageCredit(accA.AccountId, charA, 120) }, eqPlan);

            Require(store.CommitLootClaim(lootEqProt, "eq-29", accB.AccountId, charB, "Map_B", 0f, 0f, range, true, () => t0.AddSeconds(29.999)).Status == LootClaimStatus.OwnerProtected,
                "Before 30s (protectedUntil > nowUtc) must stay OwnerProtected.");
            Require(store.CommitLootClaim(lootEqProt, "eq-30", accB.AccountId, charB, "Map_B", 0f, 0f, range, true, () => t0.AddSeconds(30)).Status == LootClaimStatus.Ok,
                "Exact 30s boundary (protectedUntil == nowUtc) must unlock public pickup.");
            Require(store.CommitLootClaim(lootEq45, "eq-45", accA.AccountId, charA, "Map_B", 0f, 0f, range, true, () => t0.AddSeconds(45)).Status == LootClaimStatus.Expired,
                "Exact 45s boundary (expiresUtc == nowUtc) must reject Expired.");

            // Test real SQLite lock contention crossing expiration AND public protection boundaries
            var tBase = DateTime.UtcNow;
            var lootContendExp = Guid.NewGuid();
            var lootContendPub = Guid.NewGuid();
            var contendPlan = new LootRollPlan(
                accA.AccountId, charA, "FindBA", "Map_B", 0f, 0f,
                tBase, tBase.AddMilliseconds(90), tBase.AddMilliseconds(160),
                new[] { new LootRollItem(lootContendExp, 0, ItemCatalog.TestMaterial001Id, 2, 0f, 0f) });
            store.CommitKillSettlement(new KillReward(Guid.NewGuid(), 302, accA.AccountId, charA, MonsterCatalog.TestMonster001Id, 100002, 1),
                new[] { new DamageCredit(accA.AccountId, charA, 120) }, contendPlan);

            var pubPlan = new LootRollPlan(
                accA.AccountId, charA, "FindBA", "Map_B", 0f, 0f,
                tBase, tBase.AddMilliseconds(150), tBase.AddSeconds(30),
                new[] { new LootRollItem(lootContendPub, 0, ItemCatalog.TestMaterial002Id, 1, 0f, 0f) });
            store.CommitKillSettlement(new KillReward(Guid.NewGuid(), 303, accA.AccountId, charA, MonsterCatalog.TestMonster001Id, 100003, 1),
                new[] { new DamageCredit(accA.AccountId, charA, 120) }, pubPlan);

            using (var blocker = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath, Pooling = false }.ToString()))
            {
                blocker.Open();
                using var bTx = blocker.BeginTransaction(System.Data.IsolationLevel.Serializable);
                using var bCmd = blocker.CreateCommand();
                bCmd.Transaction = bTx;
                // First write acquires SQLite WAL write lock, blocking competing BEGIN IMMEDIATE writers until commit
                bCmd.CommandText = "UPDATE accounts SET last_login_utc = $u WHERE account_id = $aid;";
                bCmd.Parameters.AddWithValue("$u", tBase.ToString("O", CultureInfo.InvariantCulture));
                bCmd.Parameters.AddWithValue("$aid", accA.AccountId.ToString("N"));
                bCmd.ExecuteNonQuery();

                // Launch claims BEFORE tBase+160ms while external SQLite writer blocks until tBase+280ms
                LootClaimResult? expRes = null;
                LootClaimResult? pubRes = null;
                var thExp = Task.Run(() =>
                    expRes = store.CommitLootClaim(lootContendExp, "c-exp", accA.AccountId, charA, "Map_B", 0f, 0f, range, true, static () => DateTime.UtcNow));
                var thPub = Task.Run(() =>
                    pubRes = store.CommitLootClaim(lootContendPub, "c-pub", accB.AccountId, charB, "Map_B", 0f, 0f, range, true, static () => DateTime.UtcNow));

                Thread.Sleep(280);
                bTx.Commit();
                Task.WaitAll(thExp, thPub);

                Require(expRes != null && expRes.Status == LootClaimStatus.Expired,
                    $"Contended claim arriving before expiry but acquiring SQLite lock after expiry must fail Expired (got {expRes?.Status}).");
                Require(pubRes != null && pubRes.Status == LootClaimStatus.Ok,
                    $"Contended non-owner claim acquiring SQLite lock after protection ends must succeed Ok (got {pubRes?.Status}).");
            }
        }
        finally
        {
            CleanupDbFiles(dbPath);
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new Exception($"InventoryChecks failed: {message}");
    }

    private static void CleanupDbFiles(string dbPath)
    {
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var p = dbPath + suffix;
            if (File.Exists(p))
            {
                try { File.Delete(p); } catch { }
            }
        }
    }
}
