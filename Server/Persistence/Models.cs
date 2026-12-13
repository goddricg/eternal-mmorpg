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

internal readonly record struct CharacterPersistenceSnapshot(
    Guid CharacterId,
    string MapId,
    float PosX,
    float PosZ,
    int? CurrentHp,
    int? CurrentSp);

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
