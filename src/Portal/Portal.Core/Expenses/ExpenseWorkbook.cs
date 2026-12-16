using System.Globalization;
using Portal.Core.Xlsx;

namespace Portal.Core.Expenses;

/// <summary>
/// The monthly statement of one person as an Excel file (decision 68), laid out like the former Excel template of the Head Office: a head block (name, personnel number, period),
/// a table with one row per expense (date, description, <b>one column per kind of expense</b> with the amount in the column of its kind, currency, total) and below it one total row
/// per currency. The totals are live formulas (<c>SUMIFS</c> over the currency column), so the Head Office can still change a cell and the sums follow.
/// </summary>
public static class ExpenseWorkbook
{
    private const int DateColumn = 1;
    private const int DescriptionColumn = 2;
    private const int FirstCategoryColumn = 3;

    public static byte[] Build(DateOnly month, string name, string personnelNumber, DateTimeOffset generatedAt, IReadOnlyList<ExpenseLine> lines, IReadOnlyList<string> categoryOrder, IReadOnlyList<string> currencyOrder, string? costCenter = null)
    {
        var rank = categoryOrder.Select((n, i) => (n, i)).ToDictionary(x => x.n, x => x.i, StringComparer.OrdinalIgnoreCase);
        var categories = lines.Select(l => l.Category).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(c => rank.GetValueOrDefault(c, int.MaxValue)).ThenBy(c => c, StringComparer.CurrentCultureIgnoreCase).ToList();
        var currencyColumn = FirstCategoryColumn + categories.Count;
        var totalColumn = currencyColumn + 1;
        var lastColumn = Math.Max(totalColumn, 6);

        var xlsx = new SimpleXlsx();
        var sheet = xlsx.AddSheet(ExpenseReport.MonthName(month));
        sheet.SetColumnWidth(DateColumn, 12);
        sheet.SetColumnWidth(DescriptionColumn, 45);
        for (var c = FirstCategoryColumn; c < currencyColumn; c++)
        {
            sheet.SetColumnWidth(c, 16);
        }

        sheet.SetColumnWidth(currencyColumn, 16);
        sheet.SetColumnWidth(totalColumn, 14);

        sheet.SetText(1, 1, $"Spesenabrechnung – {ExpenseReport.MonthName(month)}", XlsxStyle.Title);
        for (var c = 2; c <= lastColumn; c++)
        {
            sheet.SetBlank(1, c, XlsxStyle.Title);
        }

        var last = month.AddMonths(1).AddDays(-1);
        string Day(DateOnly d) => d.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        (string Label, string Value)[] head =
        [
            ("Name", name),
            ("Personalnummer", personnelNumber),
            ("Zeitraum", $"{Day(month)} – {Day(last)}"),
            .. (string.IsNullOrWhiteSpace(costCenter) ? Array.Empty<(string, string)>() : [("Kostenstelle", costCenter)]),
            ("Erstellt am", generatedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture) + " Uhr"),
        ];
        for (var i = 0; i < head.Length; i++)
        {
            sheet.SetText(3 + i, 1, head[i].Label, XlsxStyle.Label);
            sheet.SetText(3 + i, 2, head[i].Value, XlsxStyle.Value);
        }

        var headerRow = 4 + head.Length;
        if (lines.Count == 0)
        {
            sheet.SetText(headerRow, 1, "In diesem Monat wurden keine Ausgaben erfasst.", XlsxStyle.Default);
            return xlsx.Build();
        }

        sheet.SetText(headerRow, DateColumn, "Datum", XlsxStyle.Header);
        sheet.SetText(headerRow, DescriptionColumn, "Beschreibung der Ausgaben", XlsxStyle.Header);
        for (var i = 0; i < categories.Count; i++)
        {
            sheet.SetText(headerRow, FirstCategoryColumn + i, categories[i], XlsxStyle.Header);
        }

        sheet.SetText(headerRow, currencyColumn, "Währung der Ausgabe", XlsxStyle.Header);
        sheet.SetText(headerRow, totalColumn, "Gesamt", XlsxStyle.Header);

        var ordered = lines.OrderBy(l => l.Date).ThenBy(l => l.Description, StringComparer.CurrentCultureIgnoreCase).ToList();
        var first = headerRow + 1;
        var lastRow = headerRow + ordered.Count;
        for (var i = 0; i < ordered.Count; i++)
        {
            var row = first + i;
            var line = ordered[i];
            sheet.SetDate(row, DateColumn, line.Date, XlsxStyle.Date);
            sheet.SetText(row, DescriptionColumn, line.Description, XlsxStyle.Text);
            for (var c = 0; c < categories.Count; c++)
            {
                if (string.Equals(categories[c], line.Category, StringComparison.OrdinalIgnoreCase))
                {
                    sheet.SetNumber(row, FirstCategoryColumn + c, line.Amount, XlsxStyle.Money);
                }
                else
                {
                    sheet.SetBlank(row, FirstCategoryColumn + c, XlsxStyle.Money);
                }
            }

            sheet.SetText(row, currencyColumn, line.Currency, XlsxStyle.Text);
            sheet.SetFormula(row, totalColumn, $"SUM({SimpleXlsx.Reference(row, FirstCategoryColumn)}:{SimpleXlsx.Reference(row, currencyColumn - 1)})", line.Amount, XlsxStyle.Money);
        }

        var totalRow = lastRow + 1;
        foreach (var total in ExpenseRules.Totals(lines, currencyOrder))
        {
            sheet.SetText(totalRow, DateColumn, $"Gesamt {total.Currency}", XlsxStyle.TotalLabel);
            sheet.SetBlank(totalRow, DescriptionColumn, XlsxStyle.TotalLabel);
            sheet.SetBlank(totalRow, currencyColumn, XlsxStyle.TotalLabel);

            string Sum(int column) =>
                $"SUMIFS({SimpleXlsx.ColumnName(column)}${first}:{SimpleXlsx.ColumnName(column)}${lastRow},${SimpleXlsx.ColumnName(currencyColumn)}${first}:${SimpleXlsx.ColumnName(currencyColumn)}${lastRow},\"{total.Currency.Replace("\"", "\"\"", StringComparison.Ordinal)}\")";

            for (var c = 0; c < categories.Count; c++)
            {
                var sum = lines.Where(l => string.Equals(l.Currency, total.Currency, StringComparison.OrdinalIgnoreCase) && string.Equals(l.Category, categories[c], StringComparison.OrdinalIgnoreCase)).Sum(l => l.Amount);
                sheet.SetFormula(totalRow, FirstCategoryColumn + c, Sum(FirstCategoryColumn + c), sum, XlsxStyle.TotalMoney);
            }

            sheet.SetFormula(totalRow, totalColumn, Sum(totalColumn), total.Total, XlsxStyle.TotalMoney);
            totalRow++;
        }

        return xlsx.Build();
    }
}
