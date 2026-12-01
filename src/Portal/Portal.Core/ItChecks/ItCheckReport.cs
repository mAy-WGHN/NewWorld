using System.Globalization;
using Portal.Core.Pdf;

namespace Portal.Core.ItChecks;

/// <summary>One person in the monthly report: <c>SubmittedOn</c> empty means not confirmed.</summary>
public sealed record ItCheckReportRow(
    string Name, string PersonnelNumber, DateOnly? SubmittedOn, ItScanResult? Scan, ItUpdateResult? Updates, string? Note, ItReviewState Review, string? ReviewNote);

/// <summary>The monthly report of the IT security check as a PDF (decision 57): a summary, the people with their confirmations and the people who have not confirmed yet.</summary>
public static class ItCheckReport
{
    private static readonly string[] Months = ["Januar", "Februar", "März", "April", "Mai", "Juni", "Juli", "August", "September", "Oktober", "November", "Dezember"];

    public static string MonthName(DateOnly month) => $"{Months[month.Month - 1]} {month.Year}";

    public static string ScanText(ItScanResult? result) => result switch
    {
        ItScanResult.Clean => "Keine Bedrohung",
        ItScanResult.ThreatFound => "BEDROHUNG gefunden",
        _ => "–",
    };

    public static string UpdatesText(ItUpdateResult? result) => result switch
    {
        ItUpdateResult.UpToDate => "Alles aktuell",
        ItUpdateResult.Problems => "FEHLER / Probleme",
        _ => "–",
    };

    public static string ReviewText(ItReviewState review, bool needsAttention) => !needsAttention ? string.Empty : review == ItReviewState.Resolved ? "Von der IT erledigt" : "Offen bei der IT";

    public static byte[] Build(DateOnly month, DateTimeOffset generatedAt, IReadOnlyList<ItCheckReportRow> rows)
    {
        var confirmed = rows.Where(r => r.SubmittedOn is not null).ToList();
        var open = rows.Where(r => r.SubmittedOn is null).ToList();
        var attention = confirmed.Where(r => ItCheckRules.NeedsHandling(r.Scan ?? ItScanResult.Unknown, r.Updates ?? ItUpdateResult.Unknown, r.Review)).ToList();
        var name = MonthName(month);

        var pdf = new SimplePdf($"Monatsbericht IT-Sicherheit {name}");
        pdf.Heading($"Monatsbericht IT-Sicherheit – {name}", 18);
        pdf.Text("Monatlicher Sicherheitscheck des Head Office: vollständiger Virenscan und Aktualisierung von Software, Betriebssystem und Treibern.", 10, gapAfter: 2);
        pdf.Text($"Erstellt am {generatedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture)} Uhr.", 9, gapAfter: 10);

        pdf.Heading("Zusammenfassung", 13);
        pdf.Text($"Teilnehmende: {rows.Count}", 10, gapAfter: 1);
        pdf.Text($"Bestätigt: {confirmed.Count}", 10, gapAfter: 1);
        pdf.Text($"Noch offen: {open.Count}", 10, bold: open.Count > 0, gapAfter: 1);
        pdf.Text($"Mit Aufmerksamkeit (Bedrohung oder Fehler gemeldet, oder von der IT markiert): {attention.Count}, davon von der IT erledigt: {attention.Count(r => r.Review == ItReviewState.Resolved)}", 10, bold: attention.Any(r => r.Review != ItReviewState.Resolved), gapAfter: 10);

        pdf.Heading("Bestätigungen", 13);
        if (confirmed.Count == 0)
        {
            pdf.Text("In diesem Monat hat noch niemand bestätigt.", 10, gapAfter: 10);
        }
        else
        {
            pdf.Table(
                [new PdfColumn("Name", 105), new PdfColumn("Pers.-Nr.", 50), new PdfColumn("Bestätigt", 55), new PdfColumn("Virenscan", 78), new PdfColumn("Updates", 78), new PdfColumn("Hinweis / Bearbeitung", 129)],
                [.. confirmed.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).Select(r =>
                {
                    var needs = ItCheckRules.NeedsHandling(r.Scan ?? ItScanResult.Unknown, r.Updates ?? ItUpdateResult.Unknown, r.Review);
                    var hint = string.Join(" ", new[] { r.Note, ReviewText(r.Review, needs) is { Length: > 0 } review ? $"[{review}{(r.ReviewNote is { Length: > 0 } rn ? ": " + rn : string.Empty)}]" : null }.Where(s => !string.IsNullOrWhiteSpace(s)));
                    return (IReadOnlyList<string>)[r.Name, r.PersonnelNumber, r.SubmittedOn!.Value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture), ScanText(r.Scan), UpdatesText(r.Updates), hint];
                })]);
            pdf.Space(12);
        }

        pdf.Heading("Noch nicht bestätigt", 13);
        if (open.Count == 0)
        {
            pdf.Text("Alle haben bestätigt.", 10, gapAfter: 4);
        }
        else
        {
            pdf.Table([new PdfColumn("Name", 295), new PdfColumn("Pers.-Nr.", 100), new PdfColumn("Stand", 100)], [.. open.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).Select(r => (IReadOnlyList<string>)[r.Name, r.PersonnelNumber, "offen"])]);
        }

        return pdf.Build($"IT-Sicherheit {name}");
    }
}
