using Portal.Core.OfficeHours;

namespace Portal.Core.Tests;

/// <summary>The calendar file and the Outlook link of an office hour appointment (decision 54).</summary>
public sealed class OfficeHourCalendarTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_file_has_one_event_in_utc_with_crlf_lines()
    {
        var ics = OfficeHourCalendar.Ics(Guid.Parse("00000000-0000-0000-0000-0000000000a1"), "Sprechstunde HR", "Telefonisch", Start, Start.AddMinutes(20), Start.AddDays(-3));

        ics.ShouldStartWith("BEGIN:VCALENDAR\r\n");
        ics.ShouldEndWith("END:VCALENDAR\r\n");
        ics.ShouldContain("DTSTART:20261208T120000Z\r\n");
        ics.ShouldContain("DTEND:20261208T122000Z\r\n");
        ics.ShouldContain("DTSTAMP:20261205T120000Z\r\n");
        ics.ShouldContain("SUMMARY:Sprechstunde HR\r\n");
        ics.ShouldContain("UID:000000000000000000000000000000a1@mitarbeiterportal");
        ics.Split("\r\n").ShouldAllBe(line => !line.Contains('\n'));
    }

    [Fact]
    public void Text_is_escaped_and_long_lines_are_folded_without_breaking_a_character()
    {
        OfficeHourCalendar.Escape("Eins; zwei, drei\\vier\nfünf").ShouldBe("Eins\\; zwei\\, drei\\\\vier\\nfünf");

        var ics = OfficeHourCalendar.Ics(Guid.NewGuid(), "x", new string('ä', 80), Start, Start.AddMinutes(20), Start);

        foreach (var line in ics.Split("\r\n"))
        {
            System.Text.Encoding.UTF8.GetByteCount(line).ShouldBeLessThanOrEqualTo(75);
        }

        ics.Replace("\r\n ", string.Empty, StringComparison.Ordinal).ShouldContain("DESCRIPTION:" + new string('ä', 80));
    }

    [Fact]
    public void The_outlook_link_carries_subject_body_and_times_encoded()
    {
        var link = OfficeHourCalendar.OutlookLink("Sprechstunde HR: Urlaub", "Telefonisch & ohne Gewähr", Start, Start.AddMinutes(20));

        link.ShouldStartWith("https://outlook.office.com/calendar/0/deeplink/compose");
        link.ShouldContain("subject=Sprechstunde%20HR%3A%20Urlaub");
        link.ShouldContain("body=Telefonisch%20%26%20ohne%20Gew%C3%A4hr");
        link.ShouldContain("startdt=2026-12-08T12%3A00%3A00Z");
        link.ShouldContain("enddt=2026-12-08T12%3A20%3A00Z");
    }
}
