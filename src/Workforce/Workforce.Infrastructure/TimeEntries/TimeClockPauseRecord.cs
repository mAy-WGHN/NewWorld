namespace Workforce.Infrastructure.TimeEntries;

/// <summary>When a person started their current break in the portal. One row per person, removed with the next stamp.</summary>
public sealed class TimeClockPauseRecord
{
    public Guid EmployeeId { get; set; }

    public DateTimeOffset StartedAt { get; set; }
}
