using System.Text;

namespace Portal.Core.OfficeHours;

/// <summary>The calendar file (.ics) and the link to Outlook on the web for an appointment (decision 54). No call to Microsoft is made: the person opens the link or the file.</summary>
public static class OfficeHourCalendar
{
    /// <summary>A calendar file with one event; text is escaped as iCalendar needs it, lines are folded at 75 bytes.</summary>
    public static string Ics(Guid uid, string summary, string description, DateTimeOffset start, DateTimeOffset end, DateTimeOffset stamp)
    {
        var lines = new List<string>
        {
            "BEGIN:VCALENDAR",
            "VERSION:2.0",
            "PRODID:-//Wintergerst//Mitarbeiterportal//DE",
            "CALSCALE:GREGORIAN",
            "METHOD:PUBLISH",
            "BEGIN:VEVENT",
            $"UID:{uid:N}@mitarbeiterportal",
            $"DTSTAMP:{Utc(stamp)}",
            $"DTSTART:{Utc(start)}",
            $"DTEND:{Utc(end)}",
            $"SUMMARY:{Escape(summary)}",
            $"DESCRIPTION:{Escape(description)}",
            "END:VEVENT",
            "END:VCALENDAR",
        };
        return string.Join("\r\n", lines.Select(Fold)) + "\r\n";
    }

    /// <summary>The address that opens a new event in Outlook on the web (the calendar of Teams) with the data filled in.</summary>
    public static string OutlookLink(string subject, string body, DateTimeOffset start, DateTimeOffset end) =>
        "https://outlook.office.com/calendar/0/deeplink/compose?path=%2Fcalendar%2Faction%2Fcompose&rru=addevent"
        + $"&subject={Uri.EscapeDataString(subject)}&body={Uri.EscapeDataString(body)}"
        + $"&startdt={Uri.EscapeDataString(start.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture))}"
        + $"&enddt={Uri.EscapeDataString(end.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture))}";

    private static string Utc(DateTimeOffset value) => value.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", System.Globalization.CultureInfo.InvariantCulture);

    public static string Escape(string text) =>
        text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace(";", "\\;", StringComparison.Ordinal).Replace(",", "\\,", StringComparison.Ordinal)
            .Replace("\r\n", "\\n", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal).Replace("\r", "\\n", StringComparison.Ordinal);

    private static string Fold(string line)
    {
        if (Encoding.UTF8.GetByteCount(line) <= 75)
        {
            return line;
        }

        var result = new StringBuilder();
        var bytes = 0;
        foreach (var rune in line.EnumerateRunes())
        {
            var size = rune.Utf8SequenceLength;
            if (bytes + size > (result.Length == 0 || bytes == 0 ? 75 : 74))
            {
                result.Append("\r\n ");
                bytes = 0;
            }

            result.Append(rune.ToString());
            bytes += size;
        }

        return result.ToString();
    }
}
