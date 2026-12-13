using System.Diagnostics;
using Eternal.Server.Combat;
using Eternal.Server.Monsters;
using Eternal.Server.Persistence;
using Eternal.Shared;

internal sealed partial class WorldState
{
    private readonly Guid rewardRun = Guid.NewGuid();
    private readonly IPersistenceStore? rewardStore;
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
        int depth = Interlocked.Increment(ref rewardDepth);
        if (depth > 512)
        {
            Interlocked.Decrement(ref rewardDepth);
            player.Enqueue(Protocol.StorageError);
            log($"REWARD_FAILED run={rewardRun:N} outcome={reward.Outcome} queue_full");
            return;
        }

        // Order per character. Never wait for SQLite while owning the world lock.
        var previous = player.PendingRewards;
        long queued = Stopwatch.GetTimestamp();
        Interlocked.Increment(ref rewardsSinceTick);
        player.PendingRewards = Task.Run(async () =>
        {
            try
            {
                await previous;
                for (int attempt = 1; ; attempt++)
                {
                    long start = Stopwatch.GetTimestamp();
                    try
                    {
                        var result = rewardStore.CommitReward(reward);
                        double dbMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                        lock (gate)
                        {
                            if (bySession.GetValueOrDefault(player.SessionId) == player)
                                player.ApplyProgress(result);
                        }
                        log($"REWARD run={rewardRun:N} outcome={reward.Outcome} gain={result.Gain} levels={result.Levels} duplicate={result.Duplicate} depth={depth} attempt={attempt} db_ms={dbMs:F4} calc_ms={result.CalculationMs:F6} total_ms={Stopwatch.GetElapsedTime(queued).TotalMilliseconds:F4}");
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
                    if (bySession.GetValueOrDefault(player.SessionId) == player)
                        player.Enqueue(Protocol.StorageError);
            }
            finally { Interlocked.Decrement(ref rewardDepth); }
        });
    }
}
