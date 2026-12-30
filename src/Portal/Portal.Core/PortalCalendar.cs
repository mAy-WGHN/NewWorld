using Portal.Core.Logbook;

namespace Portal.Core;

/// <summary>
/// What day and time it is for the Portal: always in the configured zone of the stores (Europe/Berlin), never in the zone of the server, so a
/// server running on UTC does not shift days, deadlines and the hour of reminders.
/// </summary>
public sealed class PortalCalendar(TimeProvider time, LogbookOptions options)
{
    public DateTimeOffset Now => ToLocal(time.GetUtcNow());

    public DateOnly Today => DayOf(time.GetUtcNow());

    public DateTimeOffset ToLocal(DateTimeOffset moment) => TimeZoneInfo.ConvertTime(moment, options.Zone);

    public DateOnly DayOf(DateTimeOffset moment) => DayOf(moment, options.Zone);

    public static DateOnly DayOf(DateTimeOffset moment, TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(moment, zone).DateTime);
}
