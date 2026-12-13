using Eternal.Server.Persistence;

var path = Path.Combine(Path.GetTempPath(), $"eternal-vitals-{Guid.NewGuid():N}.db");
try
{
    var store = new SqlitePersistenceStore(path);
    store.InitializeAndMigrate();
    var now = DateTime.UtcNow;
    var account = store.CreateAccount("fixture", "unused", now);
    var id = store.CreateCharacter(account.AccountId, "Tester", "Map_B", 1, 1, 3, now).CharacterId;
    var early = new CharacterPersistenceSnapshot(id, "Map_B", 1, 1, 3, 60);
    var dead = new CharacterPersistenceSnapshot(id, "Map_B", 2, 2, 0, 60);
    var revived = new CharacterPersistenceSnapshot(id, "Map_A", 0, 0, 150, 60);
    store.SaveCharacterStateAndVitals(dead, now);
    store.SaveCharactersAndVitalsBatch([early], now);
    if (store.FindCharacterStats(id)?.CurrentHp != 0)
        throw new Exception("Delayed autosave reversed death");
    store.SaveCharacterStateAndVitals(revived, now);
    store.SaveCharacterStateAndVitals(dead, now);
    if (store.FindCharacterStats(id)?.CurrentHp != 150 || store.FindCharacterById(id)?.MapId != "Map_A")
        throw new Exception("Delayed death reversed respawn");
    var later = new CharacterPersistenceSnapshot(id, "Map_B", 3, 3, 144, 60);
    var missing = new CharacterPersistenceSnapshot(Guid.NewGuid(), "Map_B", 0, 0, 1, 60);
    try
    {
        store.SaveCharactersAndVitalsBatch([later, missing], now);
        throw new Exception("Missing character should abort batch");
    }
    catch (PersistenceException) { }
    if (store.FindCharacterStats(id)?.CurrentHp != 150)
        throw new Exception("Failed batch committed a partial update");
    if (store.SaveCharactersAndVitalsBatch([later, dead], now) != 1 ||
        store.FindCharacterStats(id)?.CurrentHp != 144)
        throw new Exception("Rollback blocked retry or stale batch entry won");
    RewardChecks.Run(store, account.AccountId, id);
    LootChecks.Run(store, account.AccountId, id);
    InventoryChecks.Run(store, account.AccountId, id);
    Console.WriteLine("PASS delayed autosave, delayed death, rollback, retry and mixed batch");
}
finally
{
    Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    foreach (var suffix in new[] { "", "-wal", "-shm" }) File.Delete(path + suffix);
}
