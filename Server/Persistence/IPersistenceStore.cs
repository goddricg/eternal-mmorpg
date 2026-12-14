namespace Eternal.Server.Persistence;

// Provider-agnostic persistence contract isolating gameplay logic from the underlying database engine.
internal interface IPersistenceStore
{
    string ProviderName { get; }
    int SchemaVersion { get; }

    void InitializeAndMigrate();
    AccountRecord? FindAccountByUsername(string username);
    AccountRecord CreateAccount(string username, string passwordHash, DateTime utcNow);
    void UpdateAccountLastLogin(Guid accountId, DateTime utcNow);

    IReadOnlyList<CharacterRecord> ListCharactersByAccount(Guid accountId);
    CharacterRecord? FindCharacterById(Guid characterId);
    CharacterRecord CreateCharacter(Guid accountId, string name, string mapId, float posX, float posZ, int maxSlots, DateTime utcNow);
    void SaveCharacterState(Guid characterId, string mapId, float posX, float posZ, DateTime? lastLoginUtc = null);
    int SaveCharactersBatch(IReadOnlyList<(Guid CharacterId, string MapId, float PosX, float PosZ)> updates);
    void SaveCharacterStateAndVitals(CharacterPersistenceSnapshot state, DateTime utcNow);
    int SaveCharactersAndVitalsBatch(IReadOnlyList<CharacterPersistenceSnapshot> updates, DateTime utcNow);

    CharacterStatsRecord? FindCharacterStats(Guid characterId);
    void SaveCharacterStats(CharacterStatsRecord stats);

    IReadOnlyDictionary<Guid, RewardResult> CommitShares(KillReward reward, IReadOnlyList<DamageCredit> credits);
    KillSettlementResult CommitKillSettlement(KillReward reward, IReadOnlyList<DamageCredit> credits, LootRollPlan? lootPlan);
    IReadOnlyList<WorldLootRecord> LoadActiveWorldLoot(DateTime utcNow);
    int MarkWorldLootPublic(IReadOnlyList<Guid> lootIds);
    int MarkWorldLootExpired(IReadOnlyList<Guid> lootIds);

    CharacterInventorySnapshot LoadCharacterInventory(Guid characterId);
    LootClaimResult TryReplayLootClaim(
        Guid lootId,
        string requestId,
        Guid claimerAccountId,
        Guid claimerCharacterId);
    LootClaimResult CommitLootClaim(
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
        Func<string, Eternal.Shared.ItemDefinition?>? itemResolver = null);

    void BackupTo(string destinationPath);
    void Checkpoint();
}
