using System.Globalization;
using Eternal.Shared;
using Microsoft.Data.Sqlite;

namespace Eternal.Server.Persistence;

// SQLite (WAL mode) implementation of IPersistenceStore per ADR-002 and ADR-003.
internal sealed partial class SqlitePersistenceStore : IPersistenceStore
{
    public const int LatestSchemaVersion = 7;

    private readonly object dbLock = new();
    private readonly Dictionary<Guid, long> committedVitals = new();
    private readonly string dbPath;
    private readonly string connectionString;
    private readonly int defaultInventoryCapacity;

    public string ProviderName => "SQLite";
    public int SchemaVersion { get; private set; }
    public string DatabasePath => dbPath;

    public SqlitePersistenceStore(string databasePath, int defaultInventoryCapacity = InventoryConstants.DefaultCapacity)
    {
        if (string.IsNullOrWhiteSpace(databasePath))
            throw new ArgumentException("Database path cannot be empty.", nameof(databasePath));
        if (defaultInventoryCapacity < InventoryConstants.MinCapacity || defaultInventoryCapacity > InventoryConstants.MaxCapacity)
            throw new ArgumentOutOfRangeException(nameof(defaultInventoryCapacity));
        dbPath = Path.GetFullPath(databasePath);
        this.defaultInventoryCapacity = defaultInventoryCapacity;
        connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        }.ToString();
    }

    public void InitializeAndMigrate()
    {
        lock (dbLock)
        {
            try
            {
                string? dir = Path.GetDirectoryName(dbPath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);

                using var conn = OpenConfiguredConnection();
                using var tx = BeginImmediate(conn);

                ExecuteNonQuery(conn, tx,
                    """
                    CREATE TABLE IF NOT EXISTS schema_migrations (
                        version INTEGER PRIMARY KEY,
                        description TEXT NOT NULL,
                        applied_utc TEXT NOT NULL
                    );
                    """);

                int current = ReadCurrentVersion(conn, tx);
                if (current > LatestSchemaVersion)
                    throw new PersistenceException($"Database schema version {current} is newer than supported version {LatestSchemaVersion}.");

                if (current < 1)
                {
                    ExecuteNonQuery(conn, tx,
                        """
                        CREATE TABLE IF NOT EXISTS accounts (
                            account_id TEXT PRIMARY KEY,
                            username TEXT NOT NULL UNIQUE COLLATE NOCASE,
                            password_hash TEXT NOT NULL,
                            created_utc TEXT NOT NULL,
                            last_login_utc TEXT NULL
                        );
                        CREATE TABLE IF NOT EXISTS characters (
                            character_id TEXT PRIMARY KEY,
                            account_id TEXT NOT NULL,
                            name TEXT NOT NULL UNIQUE COLLATE NOCASE,
                            created_utc TEXT NOT NULL,
                            last_login_utc TEXT NULL,
                            map_id TEXT NOT NULL,
                            pos_x REAL NOT NULL,
                            pos_z REAL NOT NULL,
                            FOREIGN KEY (account_id) REFERENCES accounts(account_id) ON DELETE CASCADE
                        );
                        CREATE INDEX IF NOT EXISTS idx_characters_account_id ON characters(account_id);
                        """);

                    using var insert = conn.CreateCommand();
                    insert.Transaction = tx;
                    insert.CommandText = "INSERT INTO schema_migrations (version, description, applied_utc) VALUES ($v, $d, $t);";
                    insert.Parameters.AddWithValue("$v", 1);
                    insert.Parameters.AddWithValue("$d", "Initial accounts and characters schema");
                    insert.Parameters.AddWithValue("$t", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                    insert.ExecuteNonQuery();
                    current = 1;
                }

                if (current < 2)
                {
                    var starter = CharacterClassCatalog.VillagerStarterStats;
                    var derived = StatCalculator.Compute(CharacterClassCatalog.VillagerId, StatCalculator.MinLevel, starter);
                    ExecuteNonQuery(conn, tx,
                        """
                        CREATE TABLE IF NOT EXISTS character_stats (
                            character_id TEXT PRIMARY KEY,
                            class_id TEXT NOT NULL,
                            level INTEGER NOT NULL,
                            exp INTEGER NOT NULL,
                            stat_str INTEGER NOT NULL,
                            stat_agi INTEGER NOT NULL,
                            stat_vit INTEGER NOT NULL,
                            stat_int INTEGER NOT NULL,
                            stat_dex INTEGER NOT NULL,
                            stat_luk INTEGER NOT NULL,
                            current_hp INTEGER NOT NULL,
                            current_sp INTEGER NOT NULL,
                            updated_utc TEXT NOT NULL,
                            FOREIGN KEY (character_id) REFERENCES characters(character_id) ON DELETE CASCADE
                        );
                        """);

                    using (var backfill = conn.CreateCommand())
                    {
                        backfill.Transaction = tx;
                        backfill.CommandText =
                            """
                            INSERT OR IGNORE INTO character_stats (
                                character_id, class_id, level, exp,
                                stat_str, stat_agi, stat_vit, stat_int, stat_dex, stat_luk,
                                current_hp, current_sp, updated_utc
                            )
                            SELECT character_id, $cls, $lv, 0,
                                   $str, $agi, $vit, $int, $dex, $luk,
                                   $hp, $sp, created_utc
                            FROM characters;
                            """;
                        backfill.Parameters.AddWithValue("$cls", CharacterClassCatalog.VillagerId);
                        backfill.Parameters.AddWithValue("$lv", StatCalculator.MinLevel);
                        backfill.Parameters.AddWithValue("$str", starter.Str);
                        backfill.Parameters.AddWithValue("$agi", starter.Agi);
                        backfill.Parameters.AddWithValue("$vit", starter.Vit);
                        backfill.Parameters.AddWithValue("$int", starter.Int);
                        backfill.Parameters.AddWithValue("$dex", starter.Dex);
                        backfill.Parameters.AddWithValue("$luk", starter.Luk);
                        backfill.Parameters.AddWithValue("$hp", derived.MaxHp);
                        backfill.Parameters.AddWithValue("$sp", derived.MaxSp);
                        backfill.ExecuteNonQuery();
                    }

                    using (var insertV2 = conn.CreateCommand())
                    {
                        insertV2.Transaction = tx;
                        insertV2.CommandText = "INSERT INTO schema_migrations (version, description, applied_utc) VALUES ($v, $d, $t);";
                        insertV2.Parameters.AddWithValue("$v", 2);
                        insertV2.Parameters.AddWithValue("$d", "Add character_stats table and backfill villager defaults");
                        insertV2.Parameters.AddWithValue("$t", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                        insertV2.ExecuteNonQuery();
                    }
                    current = 2;
                }

                if (current < 3)
                {
                    ExecuteNonQuery(conn, tx, """
                        CREATE TABLE reward_receipts (
                            run_id TEXT NOT NULL, outcome_id INTEGER NOT NULL,
                            character_id TEXT NOT NULL REFERENCES characters(character_id),
                            definition TEXT NOT NULL, entity INTEGER NOT NULL,
                            generation INTEGER NOT NULL, amount INTEGER NOT NULL CHECK(amount > 0),
                            PRIMARY KEY(run_id,outcome_id),
                            UNIQUE(run_id,entity,generation)
                        );
                        INSERT INTO schema_migrations VALUES(3,'Combat reward receipts',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
                        """);
                    current = 3;
                }

                if (current < 4)
                {
                    ExecuteNonQuery(conn, tx, """
                        CREATE TABLE reward_shares (
                            run_id TEXT NOT NULL, outcome_id INTEGER NOT NULL,
                            character_id TEXT NOT NULL REFERENCES characters(character_id),
                            damage INTEGER NOT NULL CHECK(damage >= 0),
                            amount INTEGER NOT NULL CHECK(amount >= 0),
                            PRIMARY KEY(run_id,outcome_id,character_id),
                            FOREIGN KEY(run_id,outcome_id) REFERENCES reward_receipts(run_id,outcome_id)
                        );
                        INSERT INTO reward_shares SELECT run_id,outcome_id,character_id,0,amount FROM reward_receipts;
                        INSERT INTO schema_migrations VALUES(4,'Damage shares',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
                        """);
                    current = 4;
                }

                if (current < 5)
                {
                    ExecuteNonQuery(conn, tx, """
                        CREATE TABLE IF NOT EXISTS loot_outcomes (
                            run_id TEXT NOT NULL,
                            outcome_id INTEGER NOT NULL,
                            owner_character_id TEXT NOT NULL REFERENCES characters(character_id),
                            definition TEXT NOT NULL,
                            entity INTEGER NOT NULL,
                            generation INTEGER NOT NULL,
                            map_id TEXT NOT NULL,
                            pos_x REAL NOT NULL,
                            pos_z REAL NOT NULL,
                            rolled_count INTEGER NOT NULL CHECK(rolled_count >= 0),
                            created_utc TEXT NOT NULL,
                            PRIMARY KEY(run_id, outcome_id),
                            UNIQUE(run_id, entity, generation),
                            FOREIGN KEY(run_id, outcome_id) REFERENCES reward_receipts(run_id, outcome_id)
                        );
                        CREATE TABLE IF NOT EXISTS world_loot (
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
                        CREATE INDEX IF NOT EXISTS idx_world_loot_active_owner_map ON world_loot(state, owner_character_id, map_id);
                        INSERT INTO schema_migrations VALUES(5,'Durable loot outcomes and world loot',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
                        """);
                    current = 5;
                }

                if (current < 6)
                {
                    ExecuteNonQuery(conn, tx, """
                        ALTER TABLE world_loot ADD COLUMN owner_name TEXT NOT NULL DEFAULT '';
                        ALTER TABLE world_loot ADD COLUMN protected_until_utc TEXT NULL;
                        ALTER TABLE world_loot ADD COLUMN access_state TEXT NOT NULL DEFAULT 'PROTECTED';
                        UPDATE world_loot SET protected_until_utc = expires_utc WHERE protected_until_utc IS NULL;
                        UPDATE world_loot
                        SET owner_name = COALESCE((SELECT name FROM characters WHERE characters.character_id = world_loot.owner_character_id), '')
                        WHERE owner_name = '';
                        CREATE INDEX IF NOT EXISTS idx_world_loot_active_map ON world_loot(state, map_id);
                        INSERT INTO schema_migrations VALUES(6,'Ground loot map-wide visibility, 30s owner protection, and 45s expiration',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
                        """);
                    current = 6;
                }

                if (current < 7)
                {
                    ExecuteNonQuery(conn, tx, """
                        CREATE TABLE world_loot_v7 (
                            loot_id TEXT PRIMARY KEY,
                            run_id TEXT NOT NULL,
                            outcome_id INTEGER NOT NULL,
                            entry_index INTEGER NOT NULL,
                            owner_character_id TEXT NOT NULL REFERENCES characters(character_id),
                            owner_name TEXT NOT NULL DEFAULT '',
                            item_definition_id TEXT NOT NULL,
                            quantity INTEGER NOT NULL CHECK(quantity > 0),
                            map_id TEXT NOT NULL,
                            pos_x REAL NOT NULL,
                            pos_z REAL NOT NULL,
                            state TEXT NOT NULL CHECK(state IN ('ACTIVE', 'EXPIRED', 'CLAIMED')),
                            created_utc TEXT NOT NULL,
                            protected_until_utc TEXT NULL,
                            expires_utc TEXT NOT NULL,
                            access_state TEXT NOT NULL DEFAULT 'PROTECTED',
                            UNIQUE(run_id, outcome_id, entry_index),
                            FOREIGN KEY(run_id, outcome_id) REFERENCES loot_outcomes(run_id, outcome_id)
                        );
                        INSERT INTO world_loot_v7(
                            loot_id, run_id, outcome_id, entry_index, owner_character_id, owner_name,
                            item_definition_id, quantity, map_id, pos_x, pos_z, state,
                            created_utc, protected_until_utc, expires_utc, access_state
                        )
                        SELECT loot_id, run_id, outcome_id, entry_index, owner_character_id, owner_name,
                               item_definition_id, quantity, map_id, pos_x, pos_z, state,
                               created_utc, protected_until_utc, expires_utc, access_state
                        FROM world_loot;
                        DROP TABLE world_loot;
                        ALTER TABLE world_loot_v7 RENAME TO world_loot;
                        CREATE INDEX IF NOT EXISTS idx_world_loot_active_owner_map ON world_loot(state, owner_character_id, map_id);
                        CREATE INDEX IF NOT EXISTS idx_world_loot_active_map ON world_loot(state, map_id);

                        CREATE TABLE IF NOT EXISTS character_inventory_meta (
                            character_id TEXT PRIMARY KEY REFERENCES characters(character_id) ON DELETE CASCADE,
                            capacity INTEGER NOT NULL CHECK(capacity >= 1 AND capacity <= 200),
                            revision INTEGER NOT NULL DEFAULT 0 CHECK(revision >= 0),
                            updated_utc TEXT NOT NULL
                        );
                        CREATE TABLE IF NOT EXISTS character_inventory (
                            character_id TEXT NOT NULL REFERENCES characters(character_id) ON DELETE CASCADE,
                            slot_index INTEGER NOT NULL CHECK(slot_index >= 0 AND slot_index < 200),
                            item_definition_id TEXT NOT NULL,
                            quantity INTEGER NOT NULL CHECK(quantity > 0),
                            item_instance_id TEXT NOT NULL,
                            updated_utc TEXT NOT NULL,
                            PRIMARY KEY(character_id, slot_index)
                        );
                        CREATE INDEX IF NOT EXISTS idx_character_inventory_char ON character_inventory(character_id, slot_index);

                        CREATE TABLE IF NOT EXISTS loot_claims (
                            loot_id TEXT PRIMARY KEY REFERENCES world_loot(loot_id) ON DELETE CASCADE,
                            request_id TEXT NOT NULL,
                            claimer_character_id TEXT NOT NULL REFERENCES characters(character_id) ON DELETE CASCADE,
                            item_definition_id TEXT NOT NULL,
                            granted_quantity INTEGER NOT NULL CHECK(granted_quantity > 0),
                            resulting_revision INTEGER NOT NULL CHECK(resulting_revision >= 0),
                            claimed_utc TEXT NOT NULL
                        );
                        CREATE INDEX IF NOT EXISTS idx_loot_claims_char ON loot_claims(claimer_character_id, claimed_utc);
                        """);

                    using (var backfillInv = conn.CreateCommand())
                    {
                        backfillInv.Transaction = tx;
                        backfillInv.CommandText = """
                            INSERT OR IGNORE INTO character_inventory_meta (character_id, capacity, revision, updated_utc)
                            SELECT character_id, $cap, 0, created_utc FROM characters;
                            """;
                        backfillInv.Parameters.AddWithValue("$cap", defaultInventoryCapacity);
                        backfillInv.ExecuteNonQuery();
                    }

                    using (var insV7 = conn.CreateCommand())
                    {
                        insV7.Transaction = tx;
                        insV7.CommandText = "INSERT INTO schema_migrations (version, description, applied_utc) VALUES (7, 'Character inventory, claimed world loot lifecycle, and atomic loot claims', $t);";
                        insV7.Parameters.AddWithValue("$t", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                        insV7.ExecuteNonQuery();
                    }
                    current = 7;
                }

                tx.Commit();
                SchemaVersion = current;
            }
            catch (PersistenceException) { throw; }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
            {
                throw new PersistenceException($"Database initialization failed: {ex.Message}", PersistenceConflict.None, ex);
            }
        }
    }

    public AccountRecord? FindAccountByUsername(string username)
    {
        lock (dbLock)
        {
            try
            {
                using var conn = OpenConfiguredConnection();
                using var cmd = conn.CreateCommand();
                cmd.CommandText =
                    """
                    SELECT account_id, username, password_hash, created_utc, last_login_utc
                    FROM accounts
                    WHERE username = $u COLLATE NOCASE
                    LIMIT 1;
                    """;
                cmd.Parameters.AddWithValue("$u", username);
                using var reader = cmd.ExecuteReader();
                if (!reader.Read()) return null;
                return ReadAccount(reader);
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
            {
                throw new PersistenceException($"FindAccount failed: {ex.Message}", PersistenceConflict.None, ex);
            }
        }
    }

    public AccountRecord CreateAccount(string username, string passwordHash, DateTime utcNow)
    {
        lock (dbLock)
        {
            try
            {
                using var conn = OpenConfiguredConnection();
                using var tx = BeginImmediate(conn);

                Guid accountId = Guid.NewGuid();
                string created = utcNow.ToString("O", CultureInfo.InvariantCulture);

                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText =
                    """
                    INSERT INTO accounts (account_id, username, password_hash, created_utc, last_login_utc)
                    VALUES ($id, $u, $h, $c, $l);
                    """;
                cmd.Parameters.AddWithValue("$id", accountId.ToString("N"));
                cmd.Parameters.AddWithValue("$u", username);
                cmd.Parameters.AddWithValue("$h", passwordHash);
                cmd.Parameters.AddWithValue("$c", created);
                cmd.Parameters.AddWithValue("$l", created);
                cmd.ExecuteNonQuery();

                tx.Commit();
                return new AccountRecord(accountId, username, passwordHash, utcNow, utcNow);
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
            {
                throw new PersistenceException("Username already exists.", PersistenceConflict.DuplicateUsername, ex);
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
            {
                throw new PersistenceException($"CreateAccount failed: {ex.Message}", PersistenceConflict.None, ex);
            }
        }
    }

    public void UpdateAccountLastLogin(Guid accountId, DateTime utcNow)
    {
        lock (dbLock)
        {
            try
            {
                using var conn = OpenConfiguredConnection();
                using var tx = BeginImmediate(conn);
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "UPDATE accounts SET last_login_utc = $t WHERE account_id = $id;";
                cmd.Parameters.AddWithValue("$t", utcNow.ToString("O", CultureInfo.InvariantCulture));
                cmd.Parameters.AddWithValue("$id", accountId.ToString("N"));
                cmd.ExecuteNonQuery();
                tx.Commit();
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
            {
                throw new PersistenceException($"UpdateAccountLastLogin failed: {ex.Message}", PersistenceConflict.None, ex);
            }
        }
    }

    public IReadOnlyList<CharacterRecord> ListCharactersByAccount(Guid accountId)
    {
        lock (dbLock)
        {
            try
            {
                using var conn = OpenConfiguredConnection();
                using var cmd = conn.CreateCommand();
                cmd.CommandText =
                    """
                    SELECT character_id, account_id, name, created_utc, last_login_utc, map_id, pos_x, pos_z
                    FROM characters
                    WHERE account_id = $a
                    ORDER BY created_utc ASC;
                    """;
                cmd.Parameters.AddWithValue("$a", accountId.ToString("N"));
                var list = new List<CharacterRecord>();
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                    list.Add(ReadCharacter(reader));
                return list;
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
            {
                throw new PersistenceException($"ListCharacters failed: {ex.Message}", PersistenceConflict.None, ex);
            }
        }
    }

    public CharacterRecord? FindCharacterById(Guid characterId)
    {
        lock (dbLock)
        {
            try
            {
                using var conn = OpenConfiguredConnection();
                using var cmd = conn.CreateCommand();
                cmd.CommandText =
                    """
                    SELECT character_id, account_id, name, created_utc, last_login_utc, map_id, pos_x, pos_z
                    FROM characters
                    WHERE character_id = $id
                    LIMIT 1;
                    """;
                cmd.Parameters.AddWithValue("$id", characterId.ToString("N"));
                using var reader = cmd.ExecuteReader();
                return reader.Read() ? ReadCharacter(reader) : null;
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
            {
                throw new PersistenceException($"FindCharacter failed: {ex.Message}", PersistenceConflict.None, ex);
            }
        }
    }

    public CharacterRecord CreateCharacter(Guid accountId, string name, string mapId, float posX, float posZ, int maxSlots, DateTime utcNow)
    {
        lock (dbLock)
        {
            try
            {
                using var conn = OpenConfiguredConnection();
                using var tx = BeginImmediate(conn);

                using (var countCmd = conn.CreateCommand())
                {
                    countCmd.Transaction = tx;
                    countCmd.CommandText = "SELECT COUNT(*) FROM characters WHERE account_id = $a;";
                    countCmd.Parameters.AddWithValue("$a", accountId.ToString("N"));
                    long existing = (long)(countCmd.ExecuteScalar() ?? 0L);
                    if (existing >= maxSlots)
                        throw new PersistenceException("Character slot limit reached.", PersistenceConflict.SlotLimitReached);
                }

                Guid characterId = Guid.NewGuid();
                string created = utcNow.ToString("O", CultureInfo.InvariantCulture);

                using (var insert = conn.CreateCommand())
                {
                    insert.Transaction = tx;
                    insert.CommandText =
                        """
                        INSERT INTO characters (character_id, account_id, name, created_utc, last_login_utc, map_id, pos_x, pos_z)
                        VALUES ($cid, $aid, $n, $c, NULL, $m, $x, $z);
                        """;
                    insert.Parameters.AddWithValue("$cid", characterId.ToString("N"));
                    insert.Parameters.AddWithValue("$aid", accountId.ToString("N"));
                    insert.Parameters.AddWithValue("$n", name);
                    insert.Parameters.AddWithValue("$c", created);
                    insert.Parameters.AddWithValue("$m", RedweirCitySave.Key(mapId));
                    insert.Parameters.AddWithValue("$x", (double)posX);
                    insert.Parameters.AddWithValue("$z", (double)posZ);
                    insert.ExecuteNonQuery();
                }

                var starter = CharacterClassCatalog.VillagerStarterStats;
                var derived = StatCalculator.Compute(CharacterClassCatalog.VillagerId, StatCalculator.MinLevel, starter);
                using (var insertStats = conn.CreateCommand())
                {
                    insertStats.Transaction = tx;
                    insertStats.CommandText =
                        """
                        INSERT INTO character_stats (
                            character_id, class_id, level, exp,
                            stat_str, stat_agi, stat_vit, stat_int, stat_dex, stat_luk,
                            current_hp, current_sp, updated_utc
                        )
                        VALUES ($cid, $cls, $lv, 0, $str, $agi, $vit, $int, $dex, $luk, $hp, $sp, $u);
                        """;
                    insertStats.Parameters.AddWithValue("$cid", characterId.ToString("N"));
                    insertStats.Parameters.AddWithValue("$cls", CharacterClassCatalog.VillagerId);
                    insertStats.Parameters.AddWithValue("$lv", StatCalculator.MinLevel);
                    insertStats.Parameters.AddWithValue("$str", starter.Str);
                    insertStats.Parameters.AddWithValue("$agi", starter.Agi);
                    insertStats.Parameters.AddWithValue("$vit", starter.Vit);
                    insertStats.Parameters.AddWithValue("$int", starter.Int);
                    insertStats.Parameters.AddWithValue("$dex", starter.Dex);
                    insertStats.Parameters.AddWithValue("$luk", starter.Luk);
                    insertStats.Parameters.AddWithValue("$hp", derived.MaxHp);
                    insertStats.Parameters.AddWithValue("$sp", derived.MaxSp);
                    insertStats.Parameters.AddWithValue("$u", created);
                    insertStats.ExecuteNonQuery();
                }

                using (var insertInvMeta = conn.CreateCommand())
                {
                    insertInvMeta.Transaction = tx;
                    insertInvMeta.CommandText = """
                        INSERT INTO character_inventory_meta (character_id, capacity, revision, updated_utc)
                        VALUES ($cid, $cap, 0, $u);
                        """;
                    insertInvMeta.Parameters.AddWithValue("$cid", characterId.ToString("N"));
                    insertInvMeta.Parameters.AddWithValue("$cap", defaultInventoryCapacity);
                    insertInvMeta.Parameters.AddWithValue("$u", created);
                    insertInvMeta.ExecuteNonQuery();
                }

                tx.Commit();
                return new CharacterRecord(characterId, accountId, name, utcNow, null, mapId, posX, posZ);
            }
            catch (PersistenceException) { throw; }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
            {
                throw new PersistenceException("Character name already exists.", PersistenceConflict.DuplicateCharacterName, ex);
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
            {
                throw new PersistenceException($"CreateCharacter failed: {ex.Message}", PersistenceConflict.None, ex);
            }
        }
    }

    public void SaveCharacterState(Guid characterId, string mapId, float posX, float posZ, DateTime? lastLoginUtc = null)
    {
        lock (dbLock)
        {
            try
            {
                using var conn = OpenConfiguredConnection();
                using var tx = BeginImmediate(conn);
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                if (lastLoginUtc.HasValue)
                {
                    cmd.CommandText =
                        """
                        UPDATE characters
                        SET map_id = $m, pos_x = $x, pos_z = $z, last_login_utc = $l
                        WHERE character_id = $id;
                        """;
                    cmd.Parameters.AddWithValue("$l", lastLoginUtc.Value.ToString("O", CultureInfo.InvariantCulture));
                }
                else
                {
                    cmd.CommandText =
                        """
                        UPDATE characters
                        SET map_id = $m, pos_x = $x, pos_z = $z
                        WHERE character_id = $id;
                        """;
                }
                cmd.Parameters.AddWithValue("$m", RedweirCitySave.Key(mapId));
                cmd.Parameters.AddWithValue("$x", (double)posX);
                cmd.Parameters.AddWithValue("$z", (double)posZ);
                cmd.Parameters.AddWithValue("$id", characterId.ToString("N"));
                int rows = cmd.ExecuteNonQuery();
                if (rows != 1)
                    throw new PersistenceException($"Character {characterId:N} not found during save.");
                tx.Commit();
            }
            catch (PersistenceException) { throw; }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
            {
                throw new PersistenceException($"SaveCharacterState failed: {ex.Message}", PersistenceConflict.None, ex);
            }
        }
    }

    public int SaveCharactersBatch(IReadOnlyList<(Guid CharacterId, string MapId, float PosX, float PosZ)> updates)
    {
        if (updates.Count == 0) return 0;
        lock (dbLock)
        {
            try
            {
                using var conn = OpenConfiguredConnection();
                using var tx = BeginImmediate(conn);
                int total = 0;
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "UPDATE characters SET map_id = $m, pos_x = $x, pos_z = $z WHERE character_id = $id;";
                var pMap = cmd.Parameters.Add("$m", SqliteType.Text);
                var pX = cmd.Parameters.Add("$x", SqliteType.Real);
                var pZ = cmd.Parameters.Add("$z", SqliteType.Real);
                var pId = cmd.Parameters.Add("$id", SqliteType.Text);

                foreach (var u in updates)
                {
                    pMap.Value = RedweirCitySave.Key(u.MapId);
                    pX.Value = (double)u.PosX;
                    pZ.Value = (double)u.PosZ;
                    pId.Value = u.CharacterId.ToString("N");
                    total += cmd.ExecuteNonQuery();
                }

                tx.Commit();
                return total;
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
            {
                throw new PersistenceException($"SaveCharactersBatch failed: {ex.Message}", PersistenceConflict.None, ex);
            }
        }
    }

    public void SaveCharacterStateAndVitals(CharacterPersistenceSnapshot state, DateTime utcNow)
    {
        // A newer snapshot may already be committed. The batch throws on missing rows.
        SaveCharactersAndVitalsBatch(new[] { state }, utcNow);
    }

    public int SaveCharactersAndVitalsBatch(IReadOnlyList<CharacterPersistenceSnapshot> updates, DateTime utcNow)
    {
        if (updates.Count == 0) return 0;
        lock (dbLock)
        {
            try
            {
                using var conn = OpenConfiguredConnection();
                using var tx = BeginImmediate(conn);
                int total = 0;
                string updatedIso = utcNow.ToString("O", CultureInfo.InvariantCulture);

                using var charCmd = conn.CreateCommand();
                charCmd.Transaction = tx;
                charCmd.CommandText = "UPDATE characters SET map_id = $m, pos_x = $x, pos_z = $z WHERE character_id = $id;";
                var pMap = charCmd.Parameters.Add("$m", SqliteType.Text);
                var pX = charCmd.Parameters.Add("$x", SqliteType.Real);
                var pZ = charCmd.Parameters.Add("$z", SqliteType.Real);
                var pId = charCmd.Parameters.Add("$id", SqliteType.Text);

                using var statsCmd = conn.CreateCommand();
                statsCmd.Transaction = tx;
                statsCmd.CommandText = "UPDATE character_stats SET current_hp = CASE WHEN level > $captured AND $hp > 0 THEN current_hp ELSE $hp END, current_sp = CASE WHEN level > $captured THEN current_sp ELSE $sp END, updated_utc = $u WHERE character_id = $id;";
                var captured = statsCmd.Parameters.Add("$captured", SqliteType.Integer);
                var pHp = statsCmd.Parameters.Add("$hp", SqliteType.Integer);
                var pSp = statsCmd.Parameters.Add("$sp", SqliteType.Integer);
                var pU = statsCmd.Parameters.Add("$u", SqliteType.Text);
                var pSid = statsCmd.Parameters.Add("$id", SqliteType.Text);

                var written = new Dictionary<Guid, long>();
                foreach (var u in updates)
                {
                    if (written.GetValueOrDefault(u.CharacterId, committedVitals.GetValueOrDefault(u.CharacterId)) >= u.Sequence)
                        continue;
                    string idStr = u.CharacterId.ToString("N");
                    pMap.Value = RedweirCitySave.Key(u.MapId);
                    pX.Value = (double)u.PosX;
                    pZ.Value = (double)u.PosZ;
                    pId.Value = idStr;
                    int rows = charCmd.ExecuteNonQuery();
                    if (rows != 1)
                        throw new PersistenceException("Missing character during vitals save.");
                    written[u.CharacterId] = u.Sequence;
                    total += rows;

                    if (rows == 1 && u.CurrentHp.HasValue && u.CurrentSp.HasValue)
                    {
                        captured.Value = u.Level;
                        pHp.Value = u.CurrentHp.Value;
                        pSp.Value = u.CurrentSp.Value;
                        pU.Value = updatedIso;
                        pSid.Value = idStr;
                        if (statsCmd.ExecuteNonQuery() != 1)
                            throw new PersistenceException("Missing stats during vitals save.");
                    }
                }

                tx.Commit();
                foreach (var (id, sequence) in written)
                    committedVitals[id] = sequence;
                return total;
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
            {
                throw new PersistenceException($"SaveCharactersAndVitalsBatch failed: {ex.Message}", PersistenceConflict.None, ex);
            }
        }
    }

    public CharacterStatsRecord? FindCharacterStats(Guid characterId)
    {
        lock (dbLock)
        {
            try
            {
                using var conn = OpenConfiguredConnection();
                using var cmd = conn.CreateCommand();
                cmd.CommandText =
                    """
                    SELECT character_id, class_id, level, exp,
                           stat_str, stat_agi, stat_vit, stat_int, stat_dex, stat_luk,
                           current_hp, current_sp, updated_utc
                    FROM character_stats
                    WHERE character_id = $id
                    LIMIT 1;
                    """;
                cmd.Parameters.AddWithValue("$id", characterId.ToString("N"));
                using var r = cmd.ExecuteReader();
                if (!r.Read()) return null;
                return new CharacterStatsRecord(
                    Guid.ParseExact(r.GetString(0), "N"),
                    r.GetString(1),
                    r.GetInt32(2),
                    r.GetInt64(3),
                    r.GetInt32(4),
                    r.GetInt32(5),
                    r.GetInt32(6),
                    r.GetInt32(7),
                    r.GetInt32(8),
                    r.GetInt32(9),
                    r.GetInt32(10),
                    r.GetInt32(11),
                    DateTime.Parse(r.GetString(12), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind));
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
            {
                throw new PersistenceException($"FindCharacterStats failed: {ex.Message}", PersistenceConflict.None, ex);
            }
        }
    }

    public void SaveCharacterStats(CharacterStatsRecord stats)
    {
        lock (dbLock)
        {
            try
            {
                using var conn = OpenConfiguredConnection();
                using var tx = BeginImmediate(conn);
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText =
                    """
                    INSERT INTO character_stats (
                        character_id, class_id, level, exp,
                        stat_str, stat_agi, stat_vit, stat_int, stat_dex, stat_luk,
                        current_hp, current_sp, updated_utc
                    )
                    VALUES ($cid, $cls, $lv, $exp, $str, $agi, $vit, $int, $dex, $luk, $hp, $sp, $u)
                    ON CONFLICT(character_id) DO UPDATE SET
                        class_id = excluded.class_id,
                        level = excluded.level,
                        exp = excluded.exp,
                        stat_str = excluded.stat_str,
                        stat_agi = excluded.stat_agi,
                        stat_vit = excluded.stat_vit,
                        stat_int = excluded.stat_int,
                        stat_dex = excluded.stat_dex,
                        stat_luk = excluded.stat_luk,
                        current_hp = excluded.current_hp,
                        current_sp = excluded.current_sp,
                        updated_utc = excluded.updated_utc;
                    """;
                cmd.Parameters.AddWithValue("$cid", stats.CharacterId.ToString("N"));
                cmd.Parameters.AddWithValue("$cls", stats.ClassId);
                cmd.Parameters.AddWithValue("$lv", stats.Level);
                cmd.Parameters.AddWithValue("$exp", stats.Exp);
                cmd.Parameters.AddWithValue("$str", stats.Str);
                cmd.Parameters.AddWithValue("$agi", stats.Agi);
                cmd.Parameters.AddWithValue("$vit", stats.Vit);
                cmd.Parameters.AddWithValue("$int", stats.Int);
                cmd.Parameters.AddWithValue("$dex", stats.Dex);
                cmd.Parameters.AddWithValue("$luk", stats.Luk);
                cmd.Parameters.AddWithValue("$hp", stats.CurrentHp);
                cmd.Parameters.AddWithValue("$sp", stats.CurrentSp);
                cmd.Parameters.AddWithValue("$u", stats.UpdatedUtc.ToString("O", CultureInfo.InvariantCulture));
                cmd.ExecuteNonQuery();
                tx.Commit();
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
            {
                throw new PersistenceException($"SaveCharacterStats failed: {ex.Message}", PersistenceConflict.None, ex);
            }
        }
    }

    public void BackupTo(string destinationPath)
    {
        lock (dbLock)
        {
            try
            {
                string destFull = Path.GetFullPath(destinationPath);
                string? dir = Path.GetDirectoryName(destFull);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);

                DeleteIfExists(destFull);
                DeleteIfExists(destFull + "-wal");
                DeleteIfExists(destFull + "-shm");

                using var source = OpenConfiguredConnection();
                var destCs = new SqliteConnectionStringBuilder
                {
                    DataSource = destFull,
                    Mode = SqliteOpenMode.ReadWriteCreate,
                    Pooling = false
                }.ToString();

                using (var dest = new SqliteConnection(destCs))
                {
                    dest.Open();
                    source.BackupDatabase(dest);
                    VerifyIntegrity(dest);
                }
            }
            catch (PersistenceException) { throw; }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
            {
                throw new PersistenceException($"Backup failed: {ex.Message}", PersistenceConflict.None, ex);
            }
        }
    }

    public void Checkpoint()
    {
        lock (dbLock)
        {
            try
            {
                using var conn = OpenConfiguredConnection();
                ExecuteNonQuery(conn, null, "PRAGMA wal_checkpoint(TRUNCATE);");
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
            {
                throw new PersistenceException($"Checkpoint failed: {ex.Message}", PersistenceConflict.None, ex);
            }
        }
    }

    public static void RestoreFrom(string backupPath, string targetDbPath)
    {
        string srcFull = Path.GetFullPath(backupPath);
        string dstFull = Path.GetFullPath(targetDbPath);
        if (!File.Exists(srcFull))
            throw new PersistenceException($"Backup file not found: {srcFull}");

        try
        {
            // Verify backup file integrity and schema before overwriting target.
            var checkCs = new SqliteConnectionStringBuilder
            {
                DataSource = srcFull,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            }.ToString();

            using (var checkConn = new SqliteConnection(checkCs))
            {
                checkConn.Open();
                VerifyIntegrity(checkConn);
                int version = ReadCurrentVersion(checkConn, null);
                if (version < 1 || version > LatestSchemaVersion)
                    throw new PersistenceException($"Unsupported backup schema version: {version}");
            }

            string? dir = Path.GetDirectoryName(dstFull);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            DeleteIfExists(dstFull + "-wal");
            DeleteIfExists(dstFull + "-shm");
            File.Copy(srcFull, dstFull, overwrite: true);
        }
        catch (PersistenceException) { throw; }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            throw new PersistenceException($"Restore failed: {ex.Message}", PersistenceConflict.None, ex);
        }
    }

    private SqliteConnection OpenConfiguredConnection()
    {
        var conn = new SqliteConnection(connectionString);
        conn.Open();
        ExecuteNonQuery(conn, null,
            """
            PRAGMA foreign_keys = ON;
            PRAGMA busy_timeout = 5000;
            PRAGMA journal_mode = WAL;
            PRAGMA synchronous = FULL;
            """);
        return conn;
    }

    private static SqliteTransaction BeginImmediate(SqliteConnection conn) =>
        conn.BeginTransaction(System.Data.IsolationLevel.Serializable);

    private static void ExecuteNonQuery(SqliteConnection conn, SqliteTransaction? tx, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static int ReadCurrentVersion(SqliteConnection conn, SqliteTransaction? tx)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT COALESCE(MAX(version), 0) FROM schema_migrations;";
        object? result = cmd.ExecuteScalar();
        return result is long v ? (int)v : 0;
    }

    private static void VerifyIntegrity(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA integrity_check;";
        string? result = cmd.ExecuteScalar()?.ToString();
        if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
            throw new PersistenceException($"SQLite integrity check failed: {result}");
    }

    private static AccountRecord ReadAccount(SqliteDataReader r) =>
        new(
            Guid.ParseExact(r.GetString(0), "N"),
            r.GetString(1),
            r.GetString(2),
            DateTime.Parse(r.GetString(3), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            r.IsDBNull(4) ? null : DateTime.Parse(r.GetString(4), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind));

    private static CharacterRecord ReadCharacter(SqliteDataReader r) =>
        new(
            Guid.ParseExact(r.GetString(0), "N"),
            Guid.ParseExact(r.GetString(1), "N"),
            r.GetString(2),
            DateTime.Parse(r.GetString(3), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            r.IsDBNull(4) ? null : DateTime.Parse(r.GetString(4), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            r.GetString(5),
            (float)r.GetDouble(6),
            (float)r.GetDouble(7));

    private static void DeleteIfExists(string path)
    {
        if (File.Exists(path)) File.Delete(path);
    }
}
