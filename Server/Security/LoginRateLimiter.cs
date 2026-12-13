namespace Eternal.Server.Security;

// Sliding-window authentication rate limiter keyed by username and client IP.
internal sealed class LoginRateLimiter
{
    private readonly object gate = new();
    private readonly Dictionary<string, Queue<DateTime>> failures = new(StringComparer.Ordinal);
    private readonly TimeSpan window;
    private readonly int maxPerUser;
    private readonly int maxPerIp;

    public LoginRateLimiter(TimeSpan? window = null, int maxPerUser = 5, int maxPerIp = 25)
    {
        this.window = window ?? TimeSpan.FromSeconds(30);
        this.maxPerUser = maxPerUser;
        this.maxPerIp = maxPerIp;
    }

    public bool IsBlocked(string ip, string username)
    {
        lock (gate)
        {
            DateTime cutoff = DateTime.UtcNow - window;
            return CountActiveLocked($"user:{username.ToLowerInvariant()}", cutoff) >= maxPerUser ||
                   CountActiveLocked($"ip:{ip}", cutoff) >= maxPerIp;
        }
    }

    public void RecordFailure(string ip, string username)
    {
        lock (gate)
        {
            DateTime now = DateTime.UtcNow;
            DateTime cutoff = now - window;
            AddLocked($"user:{username.ToLowerInvariant()}", now, cutoff);
            AddLocked($"ip:{ip}", now, cutoff);
        }
    }

    public void ClearUser(string username)
    {
        lock (gate)
        {
            failures.Remove($"user:{username.ToLowerInvariant()}");
        }
    }

    private int CountActiveLocked(string key, DateTime cutoff)
    {
        if (!failures.TryGetValue(key, out var queue)) return 0;
        while (queue.Count > 0 && queue.Peek() < cutoff) queue.Dequeue();
        if (queue.Count == 0) failures.Remove(key);
        return queue.Count;
    }

    private void AddLocked(string key, DateTime now, DateTime cutoff)
    {
        if (!failures.TryGetValue(key, out var queue))
        {
            queue = new Queue<DateTime>();
            failures[key] = queue;
        }
        while (queue.Count > 0 && queue.Peek() < cutoff) queue.Dequeue();
        queue.Enqueue(now);
    }
}
