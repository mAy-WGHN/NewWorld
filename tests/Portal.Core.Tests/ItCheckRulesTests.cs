using System.Text;
using Portal.Core.ItChecks;
using Portal.Core.Pdf;

namespace Portal.Core.Tests;

/// <summary>The monthly IT security check (decision 57): what a confirmation needs, the reminder schedule and the PDF of the report.</summary>
public sealed class ItCheckRulesTests
{
    private static readonly DateOnly October = new(2026, 10, 1);
    private static List<string> Fields(IReadOnlyList<ItCheckProblem> problems) => [.. problems.Select(p => p.Field)];

    [Theory]
    [InlineData("2026-10", true, 2026, 10)]
    [InlineData("2027-01", true, 2027, 1)]
    [InlineData("2026-13", false, 0, 0)]
    [InlineData("2026-00", false, 0, 0)]
    [InlineData("26-10", false, 0, 0)]
    [InlineData("2026/10", false, 0, 0)]
    [InlineData("", false, 0, 0)]
    [InlineData(null, false, 0, 0)]
    public void A_month_is_read_from_text(string? text, bool ok, int year, int month)
    {
        ItCheckRules.TryParseMonth(text, out var parsed).ShouldBe(ok);
        if (ok)
        {
            parsed.ShouldBe(new DateOnly(year, month, 1));
        }
    }

    [Fact]
    public void The_month_of_a_date_is_its_first_day_also_over_the_change_of_the_year_and_in_a_leap_year()
    {
        ItCheckRules.MonthOf(new DateOnly(2026, 12, 31)).ShouldBe(new DateOnly(2026, 12, 1));
        ItCheckRules.MonthOf(new DateOnly(2028, 2, 29)).ShouldBe(new DateOnly(2028, 2, 1));
        ItCheckRules.FormatMonth(new DateOnly(2026, 3, 1)).ShouldBe("2026-03");
    }

    [Theory]
    [InlineData("clean", ItScanResult.Clean)]
    [InlineData(" ThreatFound ", ItScanResult.ThreatFound)]
    [InlineData("done", ItScanResult.Unknown)]
    [InlineData(null, ItScanResult.Unknown)]
    public void The_scan_result_is_read_from_text(string? text, ItScanResult expected) => ItCheckRules.ParseScan(text).ShouldBe(expected);

    [Theory]
    [InlineData("uptodate", ItUpdateResult.UpToDate)]
    [InlineData("PROBLEMS", ItUpdateResult.Problems)]
    [InlineData("nothing", ItUpdateResult.Unknown)]
    public void The_update_result_is_read_from_text(string? text, ItUpdateResult expected) => ItCheckRules.ParseUpdates(text).ShouldBe(expected);

    [Theory]
    [InlineData(ItScanResult.Clean, ItUpdateResult.UpToDate, false)]
    [InlineData(ItScanResult.ThreatFound, ItUpdateResult.UpToDate, true)]
    [InlineData(ItScanResult.Clean, ItUpdateResult.Problems, true)]
    [InlineData(ItScanResult.ThreatFound, ItUpdateResult.Problems, true)]
    public void A_threat_or_a_problem_needs_the_attention_of_the_IT(ItScanResult scan, ItUpdateResult updates, bool expected) => ItCheckRules.NeedsAttention(scan, updates).ShouldBe(expected);

    [Theory]
    [InlineData(ItScanResult.Clean, ItUpdateResult.UpToDate, ItReviewState.None, false)]
    [InlineData(ItScanResult.Clean, ItUpdateResult.UpToDate, ItReviewState.Open, true)] // flagged by the IT after looking at the screenshots
    [InlineData(ItScanResult.Clean, ItUpdateResult.UpToDate, ItReviewState.Resolved, true)] // handled: still shown as an entry that had to be handled
    [InlineData(ItScanResult.ThreatFound, ItUpdateResult.UpToDate, ItReviewState.None, true)]
    public void An_entry_has_to_be_handled_when_the_person_or_the_IT_found_something(ItScanResult scan, ItUpdateResult updates, ItReviewState review, bool expected) =>
        ItCheckRules.NeedsHandling(scan, updates, review).ShouldBe(expected);

    [Fact]
    public void The_IT_can_change_an_entry_in_any_direction_but_a_threat_cannot_be_no_handling_needed()
    {
        // false alarm: the person found a threat, the IT says handled; or the other way round
        ItCheckRules.ValidateEdit(ItScanResult.ThreatFound, ItUpdateResult.UpToDate, "Fund", ItReviewState.Resolved, "Fehlalarm").ShouldBeEmpty();
        ItCheckRules.ValidateEdit(ItScanResult.Clean, ItUpdateResult.UpToDate, null, ItReviewState.Open, "Warnung auf dem Screenshot").ShouldBeEmpty();
        ItCheckRules.ValidateEdit(ItScanResult.Clean, ItUpdateResult.UpToDate, null, ItReviewState.None, null).ShouldBeEmpty();
        ItCheckRules.ValidateEdit(ItScanResult.Clean, ItUpdateResult.UpToDate, null, ItReviewState.Resolved, null).ShouldBeEmpty(); // looked at and fine, no note needed
        ItCheckRules.ValidateEdit(ItScanResult.ThreatFound, ItUpdateResult.UpToDate, "Fund", ItReviewState.Open, null).ShouldBeEmpty(); // the person's report is reason enough

        Fields(ItCheckRules.ValidateEdit(ItScanResult.ThreatFound, ItUpdateResult.UpToDate, "Fund", ItReviewState.None, null)).ShouldBe(["review"]);
        Fields(ItCheckRules.ValidateEdit(ItScanResult.Clean, ItUpdateResult.Problems, null, ItReviewState.None, null)).ShouldBe(["review"]);
        Fields(ItCheckRules.ValidateEdit(ItScanResult.Clean, ItUpdateResult.UpToDate, null, ItReviewState.Open, " ")).ShouldBe(["reviewNote"]); // opened by the IT: say why
        Fields(ItCheckRules.ValidateEdit(ItScanResult.Unknown, ItUpdateResult.Unknown, null, ItReviewState.None, null)).ShouldBe(["scan", "updates"]);
        Fields(ItCheckRules.ValidateEdit(ItScanResult.Clean, ItUpdateResult.UpToDate, new string('x', 1001), ItReviewState.None, new string('y', 1001))).ShouldBe(["note", "reviewNote"]);
        Fields(ItCheckRules.ValidateEdit(ItScanResult.Clean, ItUpdateResult.UpToDate, null, ItCheckRules.ParseReview("quatsch"), null)).ShouldBe(["review"]);
    }

    [Theory]
    [InlineData("none", ItReviewState.None)]
    [InlineData(" Open ", ItReviewState.Open)]
    [InlineData("RESOLVED", ItReviewState.Resolved)]
    public void The_state_of_the_IT_is_read_from_text(string text, ItReviewState expected) => ItCheckRules.ParseReview(text).ShouldBe(expected);

    [Fact]
    public void A_confirmation_needs_both_results_both_screenshots_and_a_note_when_something_is_wrong()
    {
        ItCheckRules.ValidateSubmission(ItScanResult.Clean, ItUpdateResult.UpToDate, null, true, true).ShouldBeEmpty(); // all fine: no note needed
        Fields(ItCheckRules.ValidateSubmission(ItScanResult.Unknown, ItUpdateResult.UpToDate, null, true, true)).ShouldBe(["scan"]);
        Fields(ItCheckRules.ValidateSubmission(ItScanResult.Clean, ItUpdateResult.Unknown, null, true, true)).ShouldBe(["updates"]);
        Fields(ItCheckRules.ValidateSubmission(ItScanResult.Clean, ItUpdateResult.UpToDate, null, false, true)).ShouldBe(["scanImageId"]);
        Fields(ItCheckRules.ValidateSubmission(ItScanResult.Clean, ItUpdateResult.UpToDate, null, true, false)).ShouldBe(["updatesImageId"]);
        Fields(ItCheckRules.ValidateSubmission(ItScanResult.ThreatFound, ItUpdateResult.UpToDate, " ", true, true)).ShouldBe(["note"]);
        Fields(ItCheckRules.ValidateSubmission(ItScanResult.Clean, ItUpdateResult.Problems, null, true, true)).ShouldBe(["note"]);
        ItCheckRules.ValidateSubmission(ItScanResult.ThreatFound, ItUpdateResult.Problems, "Trojaner gefunden und in Quarantäne.", true, true).ShouldBeEmpty();
        Fields(ItCheckRules.ValidateSubmission(ItScanResult.Clean, ItUpdateResult.UpToDate, new string('x', 1001), true, true)).ShouldBe(["note"]); // too long even without attention
        Fields(ItCheckRules.ValidateSubmission(ItScanResult.Unknown, ItUpdateResult.Unknown, null, false, false)).ShouldBe(["scan", "updates", "scanImageId", "updatesImageId"]);
    }

    [Fact]
    public void The_settings_need_days_inside_every_month_and_a_due_day_not_before_the_reminder_day()
    {
        ItCheckRules.ValidateSettings(1, 10).ShouldBeEmpty();
        ItCheckRules.ValidateSettings(28, 28).ShouldBeEmpty();
        Fields(ItCheckRules.ValidateSettings(0, 10)).ShouldBe(["reminderDay"]);
        Fields(ItCheckRules.ValidateSettings(29, 29)).ShouldBe(["reminderDay", "dueDay"]); // not every month has a 29th
        Fields(ItCheckRules.ValidateSettings(5, 29)).ShouldBe(["dueDay"]);
        Fields(ItCheckRules.ValidateSettings(10, 5)).ShouldBe(["dueDay"]);
    }

    [Fact]
    public void The_check_is_due_on_the_due_day_and_overdue_the_day_after()
    {
        ItCheckRules.DueOn(October, 10).ShouldBe(new DateOnly(2026, 10, 10));
        ItCheckRules.IsOverdue(October, 10, new DateOnly(2026, 10, 10)).ShouldBeFalse();
        ItCheckRules.IsOverdue(October, 10, new DateOnly(2026, 10, 11)).ShouldBeTrue();
        ItCheckRules.IsOverdue(October, 10, new DateOnly(2026, 11, 2)).ShouldBeTrue(); // a month that is over
        ItCheckRules.DueOn(new DateOnly(2027, 2, 1), 28).ShouldBe(new DateOnly(2027, 2, 28)); // February has 28 days
    }

    [Fact]
    public void The_reminders_are_the_reminder_day_the_due_day_and_every_three_days_after_it_inside_the_month()
    {
        var settings = new ItCheckSettings(true, 1, 10);
        ItCheckRules.ReminderDates(October, settings).Select(d => d.Day).ShouldBe([1, 10, 13, 16]);
        ItCheckRules.ReminderDates(October, new ItCheckSettings(true, 10, 10)).Select(d => d.Day).ShouldBe([10, 13, 16]); // the same day only once
        ItCheckRules.ReminderDates(new DateOnly(2027, 2, 1), new ItCheckSettings(true, 1, 27)).Select(d => d.Day).ShouldBe([1, 27]); // the days after the 28th fall into March: not sent
    }

    [Fact]
    public void A_reminder_is_due_once_per_step_and_a_missed_one_is_skipped_so_only_the_latest_goes_out()
    {
        var settings = new ItCheckSettings(true, 1, 10);
        ItCheckRules.ReminderDue(October, settings, new DateOnly(2026, 9, 30), []).ShouldBeNull(); // before the month
        ItCheckRules.ReminderDue(October, settings, new DateOnly(2026, 10, 1), []).ShouldBe(0);
        ItCheckRules.ReminderDue(October, settings, new DateOnly(2026, 10, 5), [0]).ShouldBeNull(); // sent already, the next is the due day
        ItCheckRules.ReminderDue(October, settings, new DateOnly(2026, 10, 10), [0]).ShouldBe(1);
        ItCheckRules.ReminderDue(October, settings, new DateOnly(2026, 10, 16), [0, 1]).ShouldBe(3); // 13th was missed: only the latest
        ItCheckRules.ReminderDue(October, settings, new DateOnly(2026, 10, 20), [0, 1, 3]).ShouldBeNull(); // no more than four
        ItCheckRules.ReminderDue(October, settings, new DateOnly(2026, 10, 12), []).ShouldBe(1); // somebody who starts late gets the current one, not four at once
        ItCheckRules.ReminderDue(October, settings, new DateOnly(2026, 10, 14), [1]).ShouldBe(2);
    }

    // ------------------------------------------------------------------ the PDF

    private static string Text(byte[] pdf) => Encoding.ASCII.GetString(pdf);

    [Fact]
    public void The_pdf_writer_makes_a_valid_file_with_correct_offsets()
    {
        var pdf = new SimplePdf("Test");
        pdf.Heading("Überschrift (mit Klammern) \\ und Umlauten äöüß");
        pdf.Text("Ein Absatz.");
        var bytes = pdf.Build("Fuß");
        var text = Text(bytes);

        text.ShouldStartWith("%PDF-1.4");
        text.TrimEnd().ShouldEndWith("%%EOF");
        text.ShouldContain("/Type /Catalog");
        text.ShouldContain("Seite 1 von 1");
        // the start of the cross-reference table is where "startxref" says; every object starts at the offset the table gives
        var startxref = int.Parse(text[(text.LastIndexOf("startxref\n", StringComparison.Ordinal) + 10)..].Split('\n')[0], System.Globalization.CultureInfo.InvariantCulture);
        text[startxref..].ShouldStartWith("xref");
        var entries = text[(startxref + 5)..].Split('\n').Skip(2).Take(20).Where(l => l.EndsWith(" n ", StringComparison.Ordinal)).ToList();
        entries.Count.ShouldBeGreaterThan(4);
        for (var i = 0; i < entries.Count; i++)
        {
            text[int.Parse(entries[i][..10], System.Globalization.CultureInfo.InvariantCulture)..].ShouldStartWith($"{i + 1} 0 obj");
        }

        bytes.ShouldAllBe(b => b < 128); // plain ASCII: umlauts are escapes
        text.ShouldContain("\\344"); // ä in WinAnsi
        text.ShouldContain("\\\\"); // the backslash is escaped
        text.ShouldContain("\\(mit Klammern\\)");
    }

    [Fact]
    public void A_long_text_and_a_long_table_run_over_to_the_next_pages_and_the_table_header_comes_again()
    {
        var pdf = new SimplePdf("Lang");
        for (var i = 0; i < 80; i++)
        {
            pdf.Text($"Zeile {i} " + string.Join(' ', Enumerable.Repeat("Wort", 12)));
        }

        pdf.Table([new PdfColumn("Name", 200), new PdfColumn("Wert", 295)], [.. Enumerable.Range(0, 120).Select(i => (IReadOnlyList<string>)[$"Person {i}", "x"])]);
        var text = Text(pdf.Build());

        pdf.PageCount.ShouldBeGreaterThan(3);
        text.ShouldContain($"Seite {pdf.PageCount} von {pdf.PageCount}");
        System.Text.RegularExpressions.Regex.Count(text, "\\(Wert\\) Tj").ShouldBeGreaterThan(1); // the header of the table on more than one page
    }

    [Fact]
    public void Wrapping_breaks_at_spaces_cuts_very_long_words_and_keeps_every_line_inside_the_width()
    {
        var lines = SimplePdf.Wrap("Dies ist ein längerer Satz, der umgebrochen werden muss", 100, 10, false);
        lines.Count.ShouldBeGreaterThan(2);
        lines.ShouldAllBe(l => SimplePdf.Measure(l, 10, false) <= 100);
        string.Join(' ', lines).ShouldBe("Dies ist ein längerer Satz, der umgebrochen werden muss");

        var cut = SimplePdf.Wrap(new string('W', 60), 100, 10, true);
        cut.Count.ShouldBeGreaterThan(1);
        cut.ShouldAllBe(l => SimplePdf.Measure(l, 10, true) <= 100);
        string.Concat(cut).ShouldBe(new string('W', 60));
        SimplePdf.Wrap(string.Empty, 100, 10, false).ShouldBe([string.Empty]);
    }

    [Fact]
    public void The_report_lists_the_confirmations_with_the_attention_and_the_people_who_did_not_confirm()
    {
        var rows = new List<ItCheckReportRow>
        {
            new("Erika Mustermann", "10042", new DateOnly(2026, 10, 3), ItScanResult.Clean, ItUpdateResult.UpToDate, null, ItReviewState.None, null),
            new("Ben Beispiel", "10043", new DateOnly(2026, 10, 4), ItScanResult.ThreatFound, ItUpdateResult.UpToDate, "Trojaner entfernt", ItReviewState.Resolved, "Gerät neu aufgesetzt"),
            new("Rita Revisorin", "10044", new DateOnly(2026, 10, 5), ItScanResult.Clean, ItUpdateResult.Problems, "Treiber fehlt", ItReviewState.Open, null),
            new("Ingo IT", "10045", null, null, null, null, ItReviewState.None, null),
        };

        var text = Text(ItCheckReport.Build(new DateOnly(2026, 10, 1), new DateTimeOffset(2026, 11, 2, 9, 30, 0, TimeSpan.Zero), rows));

        text.ShouldContain("Monatsbericht IT-Sicherheit");
        text.ShouldContain("Oktober 2026");
        text.ShouldContain("Teilnehmende: 4");
        text.ShouldContain("Best\\344tigt: 3");
        text.ShouldContain("Noch offen: 1");
        text.ShouldContain("(Erika Mustermann)");
        text.ShouldContain("Keine Bedrohung");
        text.ShouldContain("BEDROHUNG"); // the cells wrap inside their columns
        text.ShouldContain("FEHLER");
        // the note column wraps, so the parts are on lines of their own
        text.ShouldContain("Trojaner");
        text.ShouldContain("aufgesetzt");
        text.ShouldContain("[Von");
        text.ShouldContain("[Offen");
        text.ShouldContain("(Ingo IT)");
    }

    [Fact]
    public void The_report_of_an_empty_month_and_of_a_month_where_everybody_confirmed_says_so()
    {
        var empty = Text(ItCheckReport.Build(new DateOnly(2026, 10, 1), DateTimeOffset.UnixEpoch, []));
        empty.ShouldContain("In diesem Monat hat noch niemand best\\344tigt.");

        var done = Text(ItCheckReport.Build(new DateOnly(2026, 10, 1), DateTimeOffset.UnixEpoch, [new("A", "1", new DateOnly(2026, 10, 2), ItScanResult.Clean, ItUpdateResult.UpToDate, null, ItReviewState.None, null)]));
        done.ShouldContain("Alle haben best\\344tigt.");
    }

    [Fact]
    public void The_month_names_are_german()
    {
        ItCheckReport.MonthName(new DateOnly(2026, 3, 1)).ShouldBe("März 2026");
        ItCheckReport.MonthName(new DateOnly(2026, 12, 1)).ShouldBe("Dezember 2026");
    }
}
