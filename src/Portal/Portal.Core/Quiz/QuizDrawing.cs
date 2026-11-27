namespace Portal.Core.Quiz;

/// <summary>A source of randomness; the service uses a cryptographic generator, tests a fixed series.</summary>
public interface IQuizRandom
{
    /// <summary>A number strictly between 0 and 1.</summary>
    double NextUniform();
}

/// <summary>An active question of a segment; <see cref="RunsSinceDrawn"/> is the number of runs of the person since it was drawn last (<c>null</c>: never seen).</summary>
public sealed record DrawCandidate(Guid Id, int? RunsSinceDrawn);

/// <summary>
/// Drawing the questions of a segment (decision 51, "Rotation"): the questions of the last run are out as long as at least n others remain; the rest is drawn
/// at random without replacement, questions that were seen long ago (or never) with a larger weight w(k) = 1 + 2·min(k, K)/K (Efraimidis/Spirakis: key = u^(1/w),
/// the n highest keys win).
/// </summary>
public static class QuizDrawing
{
    /// <summary>After this many runs a question counts as long forgotten (full weight).</summary>
    public const int FullWeightAfterRuns = 5;

    public static double Weight(int? runsSinceDrawn)
    {
        var k = runsSinceDrawn is null ? FullWeightAfterRuns : Math.Min(Math.Max(runsSinceDrawn.Value, 0), FullWeightAfterRuns);
        return 1 + (2.0 * k / FullWeightAfterRuns);
    }

    public static IReadOnlyList<Guid> Draw(IReadOnlyList<DrawCandidate> pool, IReadOnlySet<Guid> lastRun, int count, IQuizRandom random)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (count > pool.Count)
        {
            throw new ArgumentException("More questions asked than there are.", nameof(count));
        }

        var fresh = pool.Where(c => !lastRun.Contains(c.Id)).ToList();
        var candidates = fresh.Count >= count ? fresh : [.. pool];
        return [.. candidates
            .Select(c => (c.Id, Key: Math.Pow(random.NextUniform(), 1.0 / Weight(c.RunsSinceDrawn))))
            .OrderByDescending(x => x.Key)
            .ThenBy(x => x.Id)
            .Take(count)
            .Select(x => x.Id)];
    }

    /// <summary>Fisher–Yates; the answers of a question are shown in a different order in every run.</summary>
    public static List<T> Shuffle<T>(IEnumerable<T> items, IQuizRandom random)
    {
        var list = items.ToList();
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = Math.Min((int)(random.NextUniform() * (i + 1)), i);
            (list[i], list[j]) = (list[j], list[i]);
        }

        return list;
    }
}
