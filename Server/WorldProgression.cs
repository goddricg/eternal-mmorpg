using System.Diagnostics;
using Eternal.Server.Combat;
using Eternal.Server.Monsters;
using Eternal.Server.Persistence;
using Eternal.Shared;

internal sealed partial class WorldState
{
    private readonly Guid rewardRun = Guid.NewGuid();
    private readonly IPersistenceStore? rewardStore;
    // A contributor may leave before the monster dies. Serialize re-entry
    // with any pending grants even when no Player exists for that character.
    private readonly Dictionary<Guid, Task> pendingByCharacter = new();
    private readonly Dictionary<Guid, TaskCompletionSource> loading = new();

    public Task BeginProgressLoad(Guid character)
    {
        lock (gate)
        {
            loading.Add(character, new(TaskCreationOptions.RunContinuationsAsynchronously));
            return pendingByCharacter.GetValueOrDefault(character, Task.CompletedTask);
        }
    }

    public void EndProgressLoad(Guid character)
    {
        lock (gate)
            if (loading.Remove(character, out var ready)) ready.SetResult();
    }

    private int rewardDepth;
    private int rewardsSinceTick;

    public void SubscribeProgress(Guid session)
    {
        lock (gate)
        {
            if (!bySession.TryGetValue(session, out var player) || player.CharacterId == null) return;
            player.ExpSubscribed = true;
            player.SendProgress(0, 0);
        }
    }

    private void QueueRewardLocked(Player player, MonsterInstance monster, CombatOutcome? outcome)
    {
        if (rewardStore == null || outcome is not { DeadIsPlayer: false } || !monster.IsDead ||
            outcome.DeadEntityId != monster.EntityId || outcome.DeadGeneration != monster.SpawnGeneration ||
            outcome.KillerEntityId != player.EntityId || outcome.MapId != player.MapId ||
            player.AccountId is not Guid owner || player.CharacterId is not Guid character ||
            player.Stats == null || !player.IsAlive) return;

        var reward = new KillReward(rewardRun, outcome.OutcomeId, owner, character,
            monster.Definition.MonsterDefinitionId, monster.EntityId, monster.SpawnGeneration);
        if (reward.Amount == 0) return;
        var credits = monster.Contributions.Select(pair =>
            new DamageCredit(pair.Value.Account, pair.Key, pair.Value.Damage)).ToArray();
        var recipients = credits.Select(c => c.Character).ToHashSet();
        IEnumerable<Player> Online() => bySession.Values.Where(p =>
            p.CharacterId is Guid cid && recipients.Contains(cid));
        int depth = Interlocked.Increment(ref rewardDepth);
        if (depth > 512)
        {
            Interlocked.Decrement(ref rewardDepth);
            foreach (var recipient in Online()) recipient.Enqueue(Protocol.StorageError);
            log($"REWARD_FAILED run={rewardRun:N} outcome={reward.Outcome} queue_full");
            return;
        }

        // Order per character. Never wait for SQLite while owning the world lock.
        var previous = Task.WhenAll(recipients.SelectMany(cid => new Task[] {
            pendingByCharacter.GetValueOrDefault(cid, Task.CompletedTask),
            loading.GetValueOrDefault(cid)?.Task ?? Task.CompletedTask
        }));
        long queued = Stopwatch.GetTimestamp();
        Interlocked.Increment(ref rewardsSinceTick);
        Task? job = null;
        job = Task.Run(async () =>
        {
            try
            {
                await previous;
                for (int attempt = 1; ; attempt++)
                {
                    long start = Stopwatch.GetTimestamp();
                    try
                    {
                        var results = rewardStore.CommitShares(reward, credits);
                        double dbMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                        lock (gate)
                        {
                            foreach (var recipient in Online())
                            {
                                var share = results[recipient.CharacterId!.Value];
                                recipient.ApplyProgress(share);
                                if (share.Levels > 0)
                                    BroadcastMapLineLocked(recipient.MapId, CombatProtocol.FormatHp(
                                        recipient.EntityId, 0, recipient.CurrentHp, recipient.MaxHp,
                                        recipient.IsDead, recipient.MapId, ++tick), false, null);
                            }
                        }
                        log($"REWARD run={rewardRun:N} outcome={reward.Outcome} recipients={results.Count} gain={results.Values.Sum(r => r.Gain)} levels={results.Values.Sum(r => r.Levels)} duplicate={results[character].Duplicate} depth={depth} attempt={attempt} db_ms={dbMs:F4} calc_ms={results.Values.Sum(r => r.CalculationMs):F6} total_ms={Stopwatch.GetElapsedTime(queued).TotalMilliseconds:F4}");
                        break;
                    }
                    catch (PersistenceException) when (attempt < 3)
                    {
                        await Task.Delay(50 * attempt);
                    }
                }
            }
            catch (Exception ex)
            {
                log($"REWARD_FAILED run={rewardRun:N} outcome={reward.Outcome} error={ex.GetType().Name} total_ms={Stopwatch.GetElapsedTime(queued).TotalMilliseconds:F4}");
                lock (gate)
                    foreach (var recipient in Online()) recipient.Enqueue(Protocol.StorageError);
            }
            finally
            {
                lock (gate)
                    foreach (var cid in recipients)
                        if (pendingByCharacter.GetValueOrDefault(cid) == job)
                            pendingByCharacter.Remove(cid);
                Interlocked.Decrement(ref rewardDepth);
            }
        });
        foreach (var cid in recipients) pendingByCharacter[cid] = job;
        foreach (var recipient in Online()) recipient.PendingRewards = job;
    }
}
