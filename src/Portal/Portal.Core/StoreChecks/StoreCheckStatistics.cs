using System.Globalization;

namespace Portal.Core.StoreChecks;

/// <summary>A completed check as far as the statistics need it: no free texts, no photos, no auditor.</summary>
public sealed record StoreCheckFact(Guid StoreId, DateOnly VisitDate, IReadOnlyDictionary<string, string> Answers);

public sealed record StoreCheckCounts(int Ok, int Warn, int Bad)
{
    public static readonly StoreCheckCounts None = new(0, 0, 0);
}

public sealed record StoreCheckMonth(string Month, int Checks, StoreCheckCounts Counts);

public sealed record StoreCheckStoreFigures(Guid StoreId, int Checks, DateOnly? LastVisit, StoreCheckCounts Last, StoreCheckCounts Counts);

public sealed record StoreCheckSectionFigures(string Key, string Title, StoreCheckCounts Counts);

public sealed record StoreCheckPointFigures(string Key, string Text, string Section, StoreCheckCounts Counts);

/// <summary>A point rated "Handlungsbedarf" in one visit.</summary>
public sealed record StoreCheckFinding(Guid StoreId, DateOnly VisitDate, string Key, string Text, string Section);

public sealed record StoreCheckSummary(
    StoreCheckCounts Total, IReadOnlyList<StoreCheckMonth> Months, IReadOnlyList<StoreCheckStoreFigures> Stores, IReadOnlyList<StoreCheckSectionFigures> Sections,
    IReadOnlyList<StoreCheckPointFigures> Points, IReadOnlyList<StoreCheckFinding> Findings);

public static class StoreCheckStatistics
{
    public const int TopPoints = 10;

    /// <summary>Without dates: the year that ends today.</summary>
    public static (DateOnly From, DateOnly To) Range(DateOnly? from, DateOnly? to, DateOnly today)
    {
        var until = to ?? today;
        return (from ?? until.AddYears(-1).AddDays(1), until);
    }

    /// <summary>Fulfilled points among those that apply and were rated; <c>null</c> without any.</summary>
    public static int? Percent(int ok, int warn, int bad) =>
        ok + warn + bad == 0 ? null : (int)Math.Round(100m * ok / (ok + warn + bad), MidpointRounding.AwayFromZero);

    /// <summary>Sums up the checks. <c>points</c> carry the current wording; answers to points that are not among them are left out everywhere.</summary>
    public static StoreCheckSummary Summarise(IReadOnlyList<StoreCheckFact> facts, IReadOnlyList<Guid> storeIds, IReadOnlyList<StoreCheckSection> points)
    {
        var known = points.SelectMany(s => s.Items.Select(i => (Section: s, Item: i))).ToDictionary(x => x.Item.Key, StringComparer.Ordinal);
        var answers = facts
            .SelectMany(f => f.Answers.Where(a => known.ContainsKey(a.Key)).Select(a => (Fact: f, a.Key, Rating: a.Value)))
            .ToList();

        static StoreCheckCounts Count(IEnumerable<(StoreCheckFact Fact, string Key, string Rating)> rows)
        {
            var list = rows.Select(r => r.Rating).ToList();
            return new(list.Count(r => r == "ok"), list.Count(r => r == "warn"), list.Count(r => r == "bad"));
        }

        var months = facts
            .GroupBy(f => f.VisitDate.ToString("yyyy-MM", CultureInfo.InvariantCulture))
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new StoreCheckMonth(g.Key, g.Count(), Count(answers.Where(a => g.Contains(a.Fact)))))
            .ToList();

        var stores = storeIds.Select(id =>
        {
            var own = facts.Where(f => f.StoreId == id).OrderBy(f => f.VisitDate).ToList();
            var last = own.LastOrDefault();
            return new StoreCheckStoreFigures(
                id, own.Count, last?.VisitDate, last is null ? StoreCheckCounts.None : Count(answers.Where(a => ReferenceEquals(a.Fact, last))),
                Count(answers.Where(a => a.Fact.StoreId == id)));
        }).ToList();

        var sections = points
            .Select(s => new StoreCheckSectionFigures(s.Key, s.Title, Count(answers.Where(a => known[a.Key].Section.Key == s.Key))))
            .Where(s => s.Counts != StoreCheckCounts.None)
            .ToList();

        var worst = answers
            .GroupBy(a => a.Key)
            .Select(g => new StoreCheckPointFigures(g.Key, known[g.Key].Item.Text, known[g.Key].Section.Title, Count(g)))
            .Where(p => p.Counts.Warn + p.Counts.Bad > 0)
            .OrderByDescending(p => p.Counts.Bad)
            .ThenByDescending(p => p.Counts.Warn)
            .ThenBy(p => p.Text, StringComparer.Ordinal)
            .Take(TopPoints)
            .ToList();

        // newest visit first, within a visit in the order of the checklist
        var order = points.SelectMany(s => s.Items).Select((item, index) => (item.Key, index)).ToDictionary(x => x.Key, x => x.index, StringComparer.Ordinal);
        var findings = answers
            .Where(a => a.Rating == "bad")
            .OrderByDescending(a => a.Fact.VisitDate)
            .ThenBy(a => order[a.Key])
            .Select(a => new StoreCheckFinding(a.Fact.StoreId, a.Fact.VisitDate, a.Key, known[a.Key].Item.Text, known[a.Key].Section.Title))
            .ToList();

        return new(Count(answers), months, stores, sections, worst, findings);
    }
}
