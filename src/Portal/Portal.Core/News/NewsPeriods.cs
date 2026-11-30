namespace Portal.Core.News;

/// <summary>For which courier a post is meant (decision 55): one day, one calendar week (Monday to Sunday) or one month.</summary>
public enum NewsScope
{
    Day = 1,
    Week = 2,
    Month = 3,
}

public enum NewsStatus
{
    Draft = 1,
    Published = 2,
}

/// <summary>
/// The periods of the courier (decision 55). A post belongs to the period that starts on <c>PeriodStart</c> (the day itself, the Monday of the week, the first of the
/// month). The calendar is plain: every day counts, also Sundays and public holidays (stores that are open then need the daily courier, too). A post is
/// shown from the start of its period on; until then only the editors see it.
/// </summary>
public static class NewsPeriods
{
    /// <summary>The first day of the period a date lies in.</summary>
    public static DateOnly Start(NewsScope scope, DateOnly date) => scope switch
    {
        NewsScope.Day => date,
        NewsScope.Week => date.AddDays(-(((int)date.DayOfWeek + 6) % 7)),
        NewsScope.Month => new DateOnly(date.Year, date.Month, 1),
        _ => throw new ArgumentOutOfRangeException(nameof(scope)),
    };

    /// <summary>The last day of the period that starts on <paramref name="start"/> (inclusive).</summary>
    public static DateOnly End(NewsScope scope, DateOnly start) => scope switch
    {
        NewsScope.Day => start,
        NewsScope.Week => start.AddDays(6),
        NewsScope.Month => start.AddMonths(1).AddDays(-1),
        _ => throw new ArgumentOutOfRangeException(nameof(scope)),
    };

    /// <summary>The post is shown to everybody (published and its period has begun).</summary>
    public static bool HasBegun(DateOnly periodStart, DateOnly today) => periodStart <= today;

    /// <summary>The period lies completely in the past: nothing new can be written for it.</summary>
    public static bool IsOver(NewsScope scope, DateOnly periodStart, DateOnly today) => End(scope, periodStart) < today;

    public static NewsScope? Parse(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        "day" => NewsScope.Day,
        "week" => NewsScope.Week,
        "month" => NewsScope.Month,
        _ => null,
    };
}
