namespace Workforce.Core.Absences;

/// <summary>A period somebody was reported sick. <see cref="To"/> is missing only for old sick notes without a last day.</summary>
public sealed record SickPeriod(DateOnly From, DateOnly? To);

public static class SickPeriods
{
    /// <summary>
    /// Joins the sick notes of one person that overlap or follow each other without a gap, so that a follow-up note extends the period
    /// instead of appearing on its own (the overview shows "from when to when", not the notes).
    /// </summary>
    public static IReadOnlyList<SickPeriod> Merge(IEnumerable<SickPeriod> periods)
    {
        var result = new List<SickPeriod>();
        foreach (var next in periods.OrderBy(p => p.From))
        {
            if (result.Count > 0 && result[^1] is var last && (last.To is null || next.From.DayNumber <= last.To.Value.DayNumber + 1))
            {
                result[^1] = last with { To = last.To is { } a && next.To is { } b ? (a > b ? a : b) : null };
            }
            else
            {
                result.Add(next);
            }
        }

        return result;
    }
}
