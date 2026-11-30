namespace Portal.Core.OfficeHours;

public enum RecurrenceFrequency
{
    None = 0,
    Daily = 1,
    Weekly = 2,
    Monthly = 3,
}

public enum MonthlyMode
{
    None = 0,
    /// <summary>On a day of the month (<see cref="OfficeHourRecurrence.Day"/>, 1 to 31; a month without that day is skipped).</summary>
    DayOfMonth = 1,
    /// <summary>On the n-th weekday (<see cref="OfficeHourRecurrence.Nth"/>, 1 to 4, or 5 for the last one).</summary>
    NthWeekday = 2,
    LastDay = 3,
}

/// <summary>
/// The repetition of an office hour (decision 54), a small fixed set like the one of a calendar: once, daily, weekly (every n-th week on chosen weekdays),
/// monthly (on a day, on the n-th weekday, on the last day), ending never, on a date or after a number of dates. Everything is about calendar dates; the
/// time of day is the rule's.
/// </summary>
public sealed record OfficeHourRecurrence(
    RecurrenceFrequency Frequency = RecurrenceFrequency.None,
    int Interval = 1,
    IReadOnlySet<DayOfWeek>? Weekdays = null,
    MonthlyMode Mode = MonthlyMode.None,
    int Day = 1,
    int Nth = 1,
    DayOfWeek Weekday = DayOfWeek.Monday,
    DateOnly? Until = null,
    int? Count = null);

public sealed record OfficeHourProblem(string Field, string Message);

public static class OfficeHourDates
{
    public const int MaxInterval = 52;

    /// <summary>The dates the recurrence yields from <paramref name="start"/> on that fall between <paramref name="from"/> and <paramref name="to"/> (both included), in order.</summary>
    public static IReadOnlyList<DateOnly> Dates(DateOnly start, OfficeHourRecurrence rule, DateOnly from, DateOnly to)
    {
        var result = new List<DateOnly>();
        if (to < from)
        {
            return result;
        }

        var produced = 0;
        foreach (var date in Candidates(start, rule))
        {
            if (date > to || (rule.Until is { } until && date > until) || (rule.Count is { } count && produced >= count))
            {
                break;
            }

            produced++;
            if (date >= from)
            {
                result.Add(date);
            }
        }

        return result;
    }

    private static IEnumerable<DateOnly> Candidates(DateOnly start, OfficeHourRecurrence rule)
    {
        var interval = Math.Max(1, rule.Interval);
        switch (rule.Frequency)
        {
            case RecurrenceFrequency.None:
                yield return start;
                yield break;

            case RecurrenceFrequency.Daily:
                for (var date = start; date.Year < 2200; date = date.AddDays(interval))
                {
                    yield return date;
                }

                yield break;

            case RecurrenceFrequency.Weekly:
            {
                var days = rule.Weekdays is { Count: > 0 } chosen ? chosen : new HashSet<DayOfWeek> { start.DayOfWeek };
                var monday = start.AddDays(-(((int)start.DayOfWeek + 6) % 7)); // the week of the start date begins on Monday
                for (var week = monday; week.Year < 2200; week = week.AddDays(7 * interval))
                {
                    for (var offset = 0; offset < 7; offset++)
                    {
                        var date = week.AddDays(offset);
                        if (date >= start && days.Contains(date.DayOfWeek))
                        {
                            yield return date;
                        }
                    }
                }

                yield break;
            }

            case RecurrenceFrequency.Monthly:
                for (var month = new DateOnly(start.Year, start.Month, 1); month.Year < 2200; month = month.AddMonths(interval))
                {
                    if (MonthlyDate(month, rule, start) is { } date && date >= start)
                    {
                        yield return date;
                    }
                }

                yield break;
        }
    }

    private static DateOnly? MonthlyDate(DateOnly firstOfMonth, OfficeHourRecurrence rule, DateOnly start)
    {
        var last = DateTime.DaysInMonth(firstOfMonth.Year, firstOfMonth.Month);
        switch (rule.Mode)
        {
            case MonthlyMode.LastDay:
                return new DateOnly(firstOfMonth.Year, firstOfMonth.Month, last);
            case MonthlyMode.NthWeekday:
            {
                if (rule.Nth == 5)
                {
                    var end = new DateOnly(firstOfMonth.Year, firstOfMonth.Month, last);
                    return end.AddDays(-(((int)end.DayOfWeek - (int)rule.Weekday + 7) % 7));
                }

                var first = firstOfMonth.AddDays(((int)rule.Weekday - (int)firstOfMonth.DayOfWeek + 7) % 7);
                var nth = first.AddDays(7 * (rule.Nth - 1));
                return nth.Month == firstOfMonth.Month ? nth : null;
            }

            default:
            {
                var day = rule.Mode == MonthlyMode.DayOfMonth ? rule.Day : start.Day;
                return day <= last ? new DateOnly(firstOfMonth.Year, firstOfMonth.Month, day) : null; // a month without that day is skipped
            }
        }
    }

    public static IReadOnlyList<OfficeHourProblem> Validate(OfficeHourRecurrence rule, DateOnly start)
    {
        var problems = new List<OfficeHourProblem>();
        if (rule.Frequency == RecurrenceFrequency.None)
        {
            return problems;
        }

        if (rule.Interval is < 1 or > MaxInterval)
        {
            problems.Add(new("interval", $"Die Wiederholung gilt alle 1 bis {MaxInterval} Tage, Wochen oder Monate."));
        }

        if (rule.Frequency == RecurrenceFrequency.Weekly && rule.Weekdays is { Count: 0 })
        {
            problems.Add(new("weekdays", "Bitte mindestens einen Wochentag wählen."));
        }

        if (rule.Frequency == RecurrenceFrequency.Monthly)
        {
            switch (rule.Mode)
            {
                case MonthlyMode.DayOfMonth when rule.Day is < 1 or > 31:
                    problems.Add(new("day", "Der Tag des Monats liegt zwischen 1 und 31."));
                    break;
                case MonthlyMode.NthWeekday when rule.Nth is < 1 or > 5:
                    problems.Add(new("nth", "Bitte den ersten bis vierten oder den letzten Wochentag des Monats wählen."));
                    break;
                case MonthlyMode.None:
                    problems.Add(new("mode", "Bitte wählen, an welchem Tag des Monats die Sprechstunde stattfindet."));
                    break;
            }
        }

        if (rule.Until is { } until && until < start)
        {
            problems.Add(new("until", "Das Ende der Wiederholung liegt vor dem ersten Termin."));
        }

        if (rule.Count is < 1 or > 1000)
        {
            problems.Add(new("count", "Die Zahl der Termine liegt zwischen 1 und 1000."));
        }

        if (rule.Until is not null && rule.Count is not null)
        {
            problems.Add(new("until", "Bitte entweder ein Enddatum oder eine Zahl von Terminen angeben."));
        }

        return problems;
    }

    /// <summary>The start of a local time on a date as UTC; <c>null</c> for a time that does not exist (the hour skipped when the clocks go forward), the first one for an ambiguous time.</summary>
    public static DateTimeOffset? ToUtc(DateOnly date, TimeOnly time, TimeZoneInfo zone)
    {
        var local = date.ToDateTime(time, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(local))
        {
            return null;
        }

        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }
}
