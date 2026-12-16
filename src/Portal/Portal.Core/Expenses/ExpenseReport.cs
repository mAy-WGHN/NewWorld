using System.Globalization;
using Portal.Core.Pdf;

namespace Portal.Core.Expenses;

/// <summary>The monthly statement of one person as a PDF (decision 68): a summary of the sums per currency, then one section per currency with its entries and the sum.</summary>
public static class ExpenseReport
{
    private static readonly string[] Months = ["Januar", "Februar", "März", "April", "Mai", "Juni", "Juli", "August", "September", "Oktober", "November", "Dezember"];

    public static string MonthName(DateOnly month) => $"{Months[month.Month - 1]} {month.Year}";

    public static byte[] Build(DateOnly month, string name, string personnelNumber, DateTimeOffset generatedAt, IReadOnlyList<ExpenseLine> lines, IReadOnlyList<string> currencyOrder, string? costCenter = null)
    {
        var monthName = MonthName(month);
        var pdf = new SimplePdf($"Spesenabrechnung {monthName}");
        pdf.Heading($"Spesenabrechnung – {monthName}", 18);
        pdf.Text($"Name: {name}", 10, gapAfter: 1);
        if (!string.IsNullOrWhiteSpace(personnelNumber))
        {
            pdf.Text($"Personalnummer: {personnelNumber}", 10, gapAfter: 1);
        }

        if (!string.IsNullOrWhiteSpace(costCenter))
        {
            pdf.Text($"Kostenstelle: {costCenter}", 10, gapAfter: 1);
        }

        pdf.Text($"Erstellt am {generatedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture)} Uhr.", 9, gapAfter: 10);

        var totals = ExpenseRules.Totals(lines, currencyOrder);
        pdf.Heading("Zusammenfassung", 13);
        if (totals.Count == 0)
        {
            pdf.Text("In diesem Monat wurden keine Ausgaben erfasst.", 10, gapAfter: 4);
            return pdf.Build($"Spesenabrechnung {monthName} – {name}");
        }

        pdf.Table(
            [new PdfColumn("Währung", 200), new PdfColumn("Anzahl Ausgaben", 120), new PdfColumn("Summe", 175)],
            [.. totals.Select(t => (IReadOnlyList<string>)[t.Currency, t.Count.ToString(CultureInfo.InvariantCulture), ExpenseRules.FormatAmount(t.Total, t.Currency)])]);
        pdf.Space(12);

        foreach (var total in totals)
        {
            pdf.Heading($"Ausgaben in {total.Currency}", 13);
            pdf.Table(
                [new PdfColumn("Datum", 60), new PdfColumn("Beschreibung", 235), new PdfColumn("Art der Ausgabe", 100), new PdfColumn("Betrag", 100)],
                [.. lines.Where(l => string.Equals(l.Currency, total.Currency, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(l => l.Date).ThenBy(l => l.Description, StringComparer.CurrentCultureIgnoreCase)
                    .Select(l => (IReadOnlyList<string>)[l.Date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture), l.Description, l.Category, ExpenseRules.FormatAmount(l.Amount, l.Currency)])]);
            pdf.Space(4);
            pdf.Text($"Summe {total.Currency}: {ExpenseRules.FormatAmount(total.Total, total.Currency)}", 10, bold: true, gapAfter: 12);
        }

        return pdf.Build($"Spesenabrechnung {monthName} – {name}");
    }
}
