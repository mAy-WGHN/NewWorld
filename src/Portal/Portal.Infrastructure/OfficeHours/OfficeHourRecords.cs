using Portal.Core.OfficeHours;

namespace Portal.Infrastructure.OfficeHours;

/// <summary>An office-hour department of the Head Office (HR, Revision …). The people with <see cref="RoleName"/> (a role of Access) are its team.</summary>
public sealed class OfficeHourDepartmentRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string Name { get; set; }
    public required string RoleName { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>A topic of a department. With persons only they answer requests for it, without the whole team does.</summary>
public sealed class OfficeHourTopicRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid DepartmentId { get; set; }
    public required string Name { get; set; }
    public bool IsActive { get; set; } = true;
    public List<OfficeHourTopicPersonRecord> Persons { get; set; } = [];
}

public sealed class OfficeHourTopicPersonRecord
{
    public Guid TopicId { get; set; }
    public Guid EmployeeId { get; set; }
}

/// <summary>The rule of an office hour of a department for a topic: a window on a date, repeated as <see cref="Frequency"/> says, cut into slots. Everything is local Berlin time.</summary>
public sealed class OfficeHourRuleRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid DepartmentId { get; set; }
    public Guid TopicId { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateOnly StartDate { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }
    public int SlotMinutes { get; set; }
    public RecurrenceFrequency Frequency { get; set; }
    public int Interval { get; set; } = 1;
    /// <summary>Bit 0 = Sunday … bit 6 = Saturday (the value of <see cref="DayOfWeek"/>).</summary>
    public int WeekdayMask { get; set; }
    public MonthlyMode Mode { get; set; }
    public int Day { get; set; } = 1;
    public int Nth { get; set; } = 1;
    public DayOfWeek Weekday { get; set; } = DayOfWeek.Monday;
    public DateOnly? Until { get; set; }
    public int? Count { get; set; }
    public bool IsActive { get; set; } = true;

    public OfficeHourRecurrence ToRecurrence() => new(
        Frequency, Interval, Enum.GetValues<DayOfWeek>().Where(d => (WeekdayMask & (1 << (int)d)) != 0).ToHashSet(), Mode, Day, Nth, Weekday, Until, Count);
}

/// <summary>One date of a rule that does not take place.</summary>
public sealed class OfficeHourCancelledRecord
{
    public Guid RuleId { get; set; }
    public DateOnly Date { get; set; }
}

/// <summary>"Außer Haus" of a person: the days from-to, for one topic or for all of them.</summary>
public sealed class OfficeHourAwayRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid EmployeeId { get; set; }
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
    public Guid? TopicId { get; set; }
}

/// <summary>
/// A request for a slot. The note and the callback number are class 2: only the team of the department and the person who asks see them, they never go on the bus
/// or into a notification. <see cref="OfficeHourRequestStatus.Confirmed"/> makes the person who confirmed responsible; a slot has one confirmed request at most.
/// </summary>
public sealed class OfficeHourRequestRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid RuleId { get; set; }
    public Guid DepartmentId { get; set; }
    public Guid TopicId { get; set; }
    public DateTimeOffset SlotStart { get; set; }
    public DateTimeOffset SlotEnd { get; set; }
    public Guid RequesterId { get; set; }
    public required string Note { get; set; }
    public required string CallbackNumber { get; set; }
    public OfficeHourRequestStatus Status { get; set; }
    public Guid? ConfirmedBy { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? DecisionReason { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? TeamReminderSentAt { get; set; }
    public DateTimeOffset? DayReminderSentAt { get; set; }
}
