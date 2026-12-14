namespace Eternal.Server.Persistence;

internal sealed record AccountRecord(
    Guid AccountId,
    string Username,
    string PasswordHash,
    DateTime CreatedUtc,
    DateTime? LastLoginUtc);

internal sealed record CharacterRecord(
    Guid CharacterId,
    Guid AccountId,
    string Name,
    DateTime CreatedUtc,
    DateTime? LastLoginUtc,
    string MapId,
    float PosX,
    float PosZ);

internal sealed record CharacterStatsRecord(
    Guid CharacterId,
    string ClassId,
    int Level,
    long Exp,
    int Str,
    int Agi,
    int Vit,
    int Int,
    int Dex,
    int Luk,
    int CurrentHp,
    int CurrentSp,
    DateTime UpdatedUtc);

internal sealed record LootRollItem(
    Guid LootId,
    int EntryIndex,
    string ItemDefinitionId,
    int Quantity,
    float PosX,
    float PosZ);

internal sealed record LootRollPlan(
    Guid OwnerAccountId,
    Guid OwnerCharacterId,
    string OwnerName,
    string MapId,
    float OriginX,
    float OriginZ,
    DateTime CreatedUtc,
    DateTime ProtectedUntilUtc,
    DateTime ExpiresUtc,
    IReadOnlyList<LootRollItem> Items);

internal sealed record WorldLootRecord(
    Guid LootId,
    Guid RunId,
    long OutcomeId,
    int EntryIndex,
    Guid OwnerCharacterId,
    string OwnerName,
    string ItemDefinitionId,
    int Quantity,
    string MapId,
    float PosX,
    float PosZ,
    DateTime CreatedUtc,
    DateTime ProtectedUntilUtc,
    DateTime ExpiresUtc,
    bool IsPublic);

internal sealed record KillSettlementResult(
    IReadOnlyDictionary<Guid, RewardResult> Rewards,
    bool LootRecorded,
    bool LootDuplicate,
    IReadOnlyList<WorldLootRecord> SpawnedLoot);

internal sealed record InventorySlotRecord(
    Guid CharacterId,
    int SlotIndex,
    string ItemDefinitionId,
    int Quantity,
    Guid ItemInstanceId,
    DateTime UpdatedUtc);

internal sealed record CharacterInventorySnapshot(
    Guid CharacterId,
    int Capacity,
    long Revision,
    IReadOnlyList<InventorySlotRecord> Slots);

internal enum LootClaimStatus
{
    Ok = 0,
    NotFound = 1,
    Expired = 2,
    OwnerProtected = 3,
    WrongMap = 4,
    InventoryFull = 5,
    AlreadyClaimed = 6,
    Unauthorized = 7,
    OutOfRange = 8,
    Dead = 9
}

internal sealed record LootClaimResult(
    LootClaimStatus Status,
    Guid LootId,
    string RequestId,
    string MapId,
    string ItemDefinitionId,
    int GrantedQuantity,
    long ResultingRevision,
    IReadOnlyList<Eternal.Server.Inventory.InventorySlotMutation> Mutations,
    bool IsDuplicateReplay,
    DateTime ClaimedUtc);

internal readonly record struct CharacterPersistenceSnapshot(
    Guid CharacterId,
    string MapId,
    float PosX,
    float PosZ,
    int? CurrentHp,
    int? CurrentSp, int Level = 1)
{
    // Snapshots are captured under the world lock. Only this process can have pending writes.
    private static long nextSequence;
    public long Sequence { get; } = Interlocked.Increment(ref nextSequence);
}

internal enum PersistenceConflict
{
    None,
    DuplicateUsername,
    DuplicateCharacterName,
    SlotLimitReached
}

internal sealed class PersistenceException : Exception
{
    public PersistenceConflict Conflict { get; }

    public PersistenceException(string message, PersistenceConflict conflict = PersistenceConflict.None, Exception? inner = null)
        : base(message, inner)
    {
        Conflict = conflict;
    }
}
