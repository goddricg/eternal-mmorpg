using Eternal.Server.Persistence;
using Eternal.Shared;
using Microsoft.Data.Sqlite;

internal static class RewardChecks
{
    private static void Check(bool ok)
    {
        if (!ok) throw new Exception("Progression assertion failed");
    }

    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception($"Expected {typeof(T).Name}");
    }

    public static void Run(SqlitePersistenceStore store, Guid account, Guid id)
    {
        for (int level = 1; level < 99; level++)
            Check(Progress.Required(level) == 100 * level);
        Check(new Progress(1, 75).Gain(25) == new Progress(2, 0));
        Check(new Progress(1, 90).Gain(25) == new Progress(2, 15));
        Check(new Progress(1, 0).Gain(601) == new Progress(4, 1));
        Check(new Progress(98, 9799).Gain(25) == new Progress(99, 0));
        Check(new Progress(99, 0).Gain(25) == new Progress(99, 0));
        Reject<ArgumentOutOfRangeException>(() => new Progress(1, 0).Gain(-1));
        Reject<ArgumentOutOfRangeException>(() => new Progress(1, 0).Gain(0));
        Reject<ArgumentOutOfRangeException>(() => new Progress(1, -1).Gain(25));
        Reject<OverflowException>(() => new Progress(1, 1).Gain(long.MaxValue));
        Console.WriteLine("PASS curve, thresholds, overflow, multi-level, cap, invalid grants");

        var now = DateTime.UtcNow;
        var alt = store.CreateCharacter(account, "Another", "Map_A", 0, 0, 3, now).CharacterId;
        var kill = new KillReward(Guid.NewGuid(), 1, account, id, MonsterCatalog.TestMonster001Id, 100001, 1);
        Reject<PersistenceException>(() => store.CommitReward(kill with { Account = Guid.NewGuid() }));
        Reject<PersistenceException>(() => store.CommitReward(kill with { Definition = "Unknown" }));
        using var db = new SqliteConnection($"Data Source={store.DatabasePath}");
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "CREATE TRIGGER fail_exp BEFORE UPDATE OF exp ON character_stats BEGIN SELECT RAISE(ABORT,'fixture'); END";
        cmd.ExecuteNonQuery();
        Reject<PersistenceException>(() => store.CommitReward(kill));
        cmd.CommandText = "SELECT COUNT(*) FROM reward_receipts";
        Check((long)cmd.ExecuteScalar()! == 0 && store.FindCharacterStats(id)!.Exp == 0);
        cmd.CommandText = "DROP TRIGGER fail_exp";
        cmd.ExecuteNonQuery();
        var stale = new CharacterPersistenceSnapshot(id, "Map_A", 0, 0, 144, 60);
        var results = Enumerable.Range(0, 8).AsParallel().Select(_ => store.CommitReward(kill)).ToArray();
        Check(results.Count(r => !r.Duplicate) == 1 && results.Sum(r => r.Gain) == 25);
        Reject<PersistenceException>(() => store.CommitReward(kill with { Character = alt }));
        Reject<PersistenceException>(() => store.CommitReward(kill with { Outcome = 2 }));
        var reopened = new SqlitePersistenceStore(store.DatabasePath);
        reopened.InitializeAndMigrate();
        Check(reopened.CommitReward(kill).Duplicate);
        Parallel.Invoke(() => store.SaveCharactersAndVitalsBatch([stale], now),
            () => Parallel.For(2, 5, n => store.CommitReward(kill with { Outcome = n, Entity = 100000 + n })));
        var stats = store.FindCharacterStats(id)!;
        Check(stats.Level == 2 && stats.Exp == 0 && stats.CurrentHp == 165 && stats.CurrentSp == 65);
        Check(store.FindCharacterStats(alt)!.Exp == 0);
        Check(store.CommitReward(kill with { Run = Guid.NewGuid() }).State == new Progress(2, 25));
        var split = kill with { Run = Guid.NewGuid() };
        DamageCredit[] contributors = [new(account, id, 96), new(account, alt, 24)];
        cmd.CommandText = $"UPDATE character_stats SET current_hp=0, exp=95 WHERE character_id='{alt:N}'";
        cmd.ExecuteNonQuery();
        cmd.CommandText = $"CREATE TRIGGER fail_second BEFORE UPDATE OF exp ON character_stats WHEN old.character_id='{alt:N}' BEGIN SELECT RAISE(ABORT,'fixture'); END";
        cmd.ExecuteNonQuery();
        Reject<PersistenceException>(() => store.CommitShares(split, contributors));
        Check(store.FindCharacterStats(id)!.Exp == 25 && store.FindCharacterStats(alt)!.Exp == 95);
        cmd.CommandText = "DROP TRIGGER fail_second";
        cmd.ExecuteNonQuery();
        var shares = store.CommitShares(split, contributors);
        Check(shares[id].Gain == 20 && shares[alt].Gain == 5);
        Check(store.FindCharacterStats(alt) is { Level: 2, CurrentHp: 0, Exp: 0 });
        Check(store.CommitShares(split, contributors).Values.All(r => r.Duplicate && r.Gain == 0));
        store.SaveCharacterStateAndVitals(new(id, "Map_A", 0, 0, 2, 1, 1), now);
        Check(store.FindCharacterStats(id) is { CurrentHp: 165, CurrentSp: 65, Exp: 45 });
        Console.WriteLine("PASS 20+5, rollback second recipient, dead level-up, stale refill, split replay");
        Console.WriteLine("PASS ownership, atomic rollback, duplicate/conflict, replay, new run, concurrent autosave, isolation");
    }
}
