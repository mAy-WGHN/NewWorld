namespace Portal.Core.OfficeHours;

public enum OfficeHourRequestStatus
{
    Requested = 0,
    Confirmed = 1,
    Declined = 2,
    Cancelled = 3,
}

/// <summary>A time off of a person ("Außer Haus"): the days from-to (both included), for one topic or, without a topic, for all of them.</summary>
public sealed record OfficeHourAway(Guid EmployeeId, DateOnly From, DateOnly To, Guid? TopicId);

/// <summary>Slots, who can take a request and the time rules (decision 54).</summary>
public static class OfficeHourSlots
{
    /// <summary>Requests need this much time before the slot, and cancelling is possible until this much before it.</summary>
    public static readonly TimeSpan Lead = TimeSpan.FromHours(24);

    /// <summary>How far ahead a slot can be requested.</summary>
    public const int MaxDaysAhead = 60;

    public const int MinSlotMinutes = 5;
    public const int MaxSlotMinutes = 240;

    /// <summary>The slots of one window on one date: the window is cut into pieces of <paramref name="slotMinutes"/> from its start, a piece that does not fit before the end is dropped.</summary>
    public static IReadOnlyList<(DateTimeOffset Start, DateTimeOffset End)> Slots(DateOnly date, TimeOnly start, TimeOnly end, int slotMinutes, TimeZoneInfo zone)
    {
        var result = new List<(DateTimeOffset, DateTimeOffset)>();
        if (slotMinutes < MinSlotMinutes || end <= start)
        {
            return result;
        }

        for (var from = start; from.AddMinutes(slotMinutes) <= end && from.AddMinutes(slotMinutes) > from; from = from.AddMinutes(slotMinutes))
        {
            if (OfficeHourDates.ToUtc(date, from, zone) is { } begin)
            {
                result.Add((begin, begin.AddMinutes(slotMinutes)));
            }
        }

        return result;
    }

    public static IReadOnlyList<OfficeHourProblem> ValidateWindow(TimeOnly start, TimeOnly end, int slotMinutes)
    {
        var problems = new List<OfficeHourProblem>();
        if (end <= start)
        {
            problems.Add(new("endTime", "Das Ende muss nach dem Beginn liegen."));
        }

        if (slotMinutes is < MinSlotMinutes or > MaxSlotMinutes)
        {
            problems.Add(new("slotMinutes", $"Ein Termin dauert {MinSlotMinutes} bis {MaxSlotMinutes} Minuten."));
        }
        else if (end > start && (end - start).TotalMinutes < slotMinutes)
        {
            problems.Add(new("slotMinutes", "Der Zeitraum ist kürzer als ein Termin."));
        }

        return problems;
    }

    /// <summary>
    /// Who of the responsible people is in on a date for a topic: everybody except those who are away for it (away for all topics, or for this one).
    /// A slot can only be requested while somebody is.
    /// </summary>
    public static IReadOnlyList<Guid> Present(IEnumerable<Guid> responsible, DateOnly date, Guid topicId, IEnumerable<OfficeHourAway> away)
    {
        var out_ = away.Where(a => a.From <= date && date <= a.To && (a.TopicId is null || a.TopicId == topicId)).Select(a => a.EmployeeId).ToHashSet();
        return [.. responsible.Where(p => !out_.Contains(p))];
    }

    public static bool CanRequest(DateTimeOffset slotStart, DateTimeOffset now) =>
        slotStart - now >= Lead && slotStart - now <= TimeSpan.FromDays(MaxDaysAhead);

    public static bool CanCancel(DateTimeOffset slotStart, DateTimeOffset now) => slotStart - now >= Lead;
}
