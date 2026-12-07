namespace Portal.Core.Closing;

/// <summary>A run of a store on a day, as far as the statistics care: it was started, and whether it was completed.</summary>
public sealed record ClosingRunFact(Guid StoreId, DateOnly Day, bool Completed);

/// <summary>
/// One day: how many stores had to close (<c>Expected</c>), how many completed, how many started without completing, how many did nothing (<c>Missed</c>, only for
/// days that are over) and how many did not start yet (<c>NotYet</c>, only today).
/// </summary>
public sealed record ClosingDayStat(DateOnly Day, int Expected, int Completed, int Started, int Missed, int NotYet);

/// <summary>
/// One store over the range: <c>Evaluated</c> is the number of days that count (every day that is over, and today only once the store started), <c>Completed</c> the
/// days it completed the closing, <c>Started</c> the days it started but did not complete, <c>Missed</c> the days that are over without any run. <c>TodayState</c> is
/// <c>done</c>, <c>open</c> or <c>none</c>, empty if today is not in the range.
/// </summary>
public sealed record ClosingStoreStat(Guid StoreId, int Evaluated, int Completed, int Started, int Missed, string TodayState);

/// <summary>
/// The statistics of the closing wizard (concept in <c>docs/ladenschluss.md</c>): which stores had to close (those that show at least one module now; there is no
/// history of the assignment), and how many of them did it, did it only half or not at all, by day and by store. "Done correctly" is a completed run: every point
/// ticked, every embedded form done and, where the store has it, the signature given (the service completes a run only then).
/// </summary>
public static class ClosingStatistics
{
    /// <summary>The longest range that is evaluated at once (days).</summary>
    public const int MaxDays = 92;

    /// <summary>The range as it is evaluated: never after today, never longer than <see cref="MaxDays"/> (the end counts).</summary>
    public static (DateOnly Since, DateOnly Until) Range(DateOnly? from, DateOnly? to, DateOnly today)
    {
        var until = to is { } t && t < today ? t : today;
        var since = from ?? until.AddDays(-29);
        if (since > until)
        {
            since = until;
        }

        if (until.DayNumber - since.DayNumber + 1 > MaxDays)
        {
            since = until.AddDays(-(MaxDays - 1));
        }

        return (since, until);
    }

    public static IReadOnlyList<ClosingDayStat> PerDay(IReadOnlyCollection<Guid> obligated, IEnumerable<ClosingRunFact> runs, DateOnly since, DateOnly until, DateOnly today)
    {
        var byDay = runs.Where(r => obligated.Contains(r.StoreId)).GroupBy(r => r.Day).ToDictionary(g => g.Key, g => g.GroupBy(r => r.StoreId).Select(s => s.Any(r => r.Completed)).ToList());
        var days = new List<ClosingDayStat>();
        for (var day = since; day <= until; day = day.AddDays(1))
        {
            var stores = byDay.GetValueOrDefault(day) ?? [];
            var completed = stores.Count(done => done);
            var started = stores.Count - completed;
            var none = obligated.Count - completed - started;
            days.Add(new ClosingDayStat(day, obligated.Count, completed, started, day < today ? none : 0, day == today ? none : 0));
        }

        return days;
    }

    public static IReadOnlyList<ClosingStoreStat> PerStore(IReadOnlyCollection<Guid> obligated, IEnumerable<ClosingRunFact> runs, DateOnly since, DateOnly until, DateOnly today)
    {
        var byStore = runs.GroupBy(r => r.StoreId).ToDictionary(g => g.Key, g => g.GroupBy(r => r.Day).ToDictionary(d => d.Key, d => d.Any(r => r.Completed)));
        var result = new List<ClosingStoreStat>();
        foreach (var store in obligated)
        {
            var own = byStore.GetValueOrDefault(store) ?? [];
            int evaluated = 0, completed = 0, started = 0, missed = 0;
            for (var day = since; day <= until; day = day.AddDays(1))
            {
                if (own.TryGetValue(day, out var done))
                {
                    evaluated++;
                    if (done)
                    {
                        completed++;
                    }
                    else
                    {
                        started++;
                    }
                }
                else if (day < today)
                {
                    evaluated++;
                    missed++;
                }
            }

            var todayState = today < since || today > until ? string.Empty : own.TryGetValue(today, out var finished) ? (finished ? "done" : "open") : "none";
            result.Add(new ClosingStoreStat(store, evaluated, completed, started, missed, todayState));
        }

        return result;
    }
}
