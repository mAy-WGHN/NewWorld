namespace Access.Core.Login;

public sealed class LoginThrottleOptions
{
    public int MaxFailures { get; set; } = 5;

    public TimeSpan Window { get; set; } = TimeSpan.FromMinutes(15);
}

/// <summary>
/// Counts attempts per key within a sliding window and locks the key when the maximum is reached. An attempt counts from the
/// moment it starts, so overlapping attempts cannot pass the limit; it stays counted as a failure unless it is taken back.
/// In memory, per instance (like the archived service). Time from <see cref="TimeProvider"/>.
/// </summary>
public sealed class LoginThrottle(TimeProvider time, LoginThrottleOptions options)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, List<DateTimeOffset>> _attempts = new(StringComparer.Ordinal);
    private DateTimeOffset _lastSweep = time.GetUtcNow();

    /// <summary>Keys currently held in memory.</summary>
    public int TrackedKeys
    {
        get
        {
            lock (_gate)
            {
                return _attempts.Count;
            }
        }
    }

    /// <summary>
    /// Counts an attempt for the key. <c>null</c> if <paramref name="maxFailures"/> already lie within the window; then
    /// <paramref name="until"/> is when the oldest leaves it. The returned value takes the attempt back with <see cref="Release"/>.
    /// </summary>
    public DateTimeOffset? TryAcquire(string key, int maxFailures, out DateTimeOffset until)
    {
        lock (_gate)
        {
            var now = time.GetUtcNow();
            Sweep(now);
            var recent = Recent(key, now);
            if (recent is not null && recent.Count >= maxFailures)
            {
                until = recent.Min() + options.Window;
                return null;
            }

            if (recent is null)
            {
                _attempts[key] = recent = [];
            }

            recent.Add(now);
            until = default;
            return now;
        }
    }

    /// <summary>Takes one attempt back: it was not a failure.</summary>
    public void Release(string key, DateTimeOffset attempt)
    {
        lock (_gate)
        {
            if (_attempts.TryGetValue(key, out var list) && list.Remove(attempt) && list.Count == 0)
            {
                _attempts.Remove(key);
            }
        }
    }

    /// <summary>Forgets all attempts of the key.</summary>
    public void RecordSuccess(string key)
    {
        lock (_gate)
        {
            _attempts.Remove(key);
        }
    }

    public int Failures(string key)
    {
        lock (_gate)
        {
            return Recent(key, time.GetUtcNow())?.Count ?? 0;
        }
    }

    private List<DateTimeOffset>? Recent(string key, DateTimeOffset now)
    {
        if (!_attempts.TryGetValue(key, out var list))
        {
            return null;
        }

        list.RemoveAll(t => t <= now - options.Window);
        if (list.Count > 0)
        {
            return list;
        }

        _attempts.Remove(key);
        return null;
    }

    /// <summary>Once per window, drops keys that nobody asks about any more (every guessed number would otherwise stay for ever).</summary>
    private void Sweep(DateTimeOffset now)
    {
        if (now - _lastSweep < options.Window)
        {
            return;
        }

        _lastSweep = now;
        foreach (var key in _attempts.Keys.ToList())
        {
            Recent(key, now);
        }
    }
}
