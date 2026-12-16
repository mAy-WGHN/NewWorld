using System.IO.Compression;
using System.Xml.Linq;
using Portal.Core.Expenses;
using Portal.Core.Xlsx;

namespace Portal.Core.Tests;

/// <summary>The small Excel writer (no package) and the expense workbook built with it (decision 68).</summary>
public sealed class SimpleXlsxTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    private static Dictionary<string, string> Parts(byte[] file)
    {
        using var zip = new ZipArchive(new MemoryStream(file), ZipArchiveMode.Read);
        return zip.Entries.ToDictionary(e => e.FullName, e =>
        {
            using var reader = new StreamReader(e.Open());
            return reader.ReadToEnd();
        });
    }

    private static XElement Cell(string sheetXml, string reference) =>
        XDocument.Parse(sheetXml).Descendants(Main + "c").Single(c => (string?)c.Attribute("r") == reference);

    [Fact]
    public void A_file_is_a_zip_of_well_formed_parts_with_the_sheet_in_it()
    {
        var xlsx = new SimpleXlsx();
        var sheet = xlsx.AddSheet("Mai 2026");
        sheet.SetText(1, 1, "Hallo", XlsxStyle.Title);

        var parts = Parts(xlsx.Build());

        parts.Keys.ShouldBe(["[Content_Types].xml", "_rels/.rels", "xl/workbook.xml", "xl/_rels/workbook.xml.rels", "xl/styles.xml", "xl/worksheets/sheet1.xml"], ignoreOrder: true);
        foreach (var part in parts.Values)
        {
            XDocument.Parse(part); // every part is well-formed XML
        }

        parts["xl/workbook.xml"].ShouldContain("name=\"Mai 2026\"");
    }

    [Fact]
    public void Text_numbers_dates_and_formulas_are_written_as_cells_of_their_kind()
    {
        var xlsx = new SimpleXlsx();
        var sheet = xlsx.AddSheet("Blatt");
        sheet.SetText(1, 1, "Taxi & \"Bahn\" <a>", XlsxStyle.Text);
        sheet.SetNumber(2, 3, 12.5m, XlsxStyle.Money);
        sheet.SetDate(3, 2, new DateOnly(2026, 12, 11), XlsxStyle.Date);
        sheet.SetFormula(4, 28, "SUM(A1:A3)", 12.5m, XlsxStyle.TotalMoney);

        var xml = Parts(xlsx.Build())["xl/worksheets/sheet1.xml"];

        Cell(xml, "A1").Descendants(Main + "t").Single().Value.ShouldBe("Taxi & \"Bahn\" <a>");
        Cell(xml, "A1").Attribute("t")!.Value.ShouldBe("inlineStr");
        Cell(xml, "C2").Element(Main + "v")!.Value.ShouldBe("12.5");
        Cell(xml, "B3").Element(Main + "v")!.Value.ShouldBe("46367"); // days since 1899-12-30
        Cell(xml, "AB4").Element(Main + "f")!.Value.ShouldBe("SUM(A1:A3)");
        Cell(xml, "AB4").Element(Main + "v")!.Value.ShouldBe("12.5");
    }

    [Fact]
    public void Cells_are_written_in_the_order_of_rows_and_columns_whatever_the_order_they_were_set_in()
    {
        var xlsx = new SimpleXlsx();
        var sheet = xlsx.AddSheet("Blatt");
        sheet.SetText(3, 2, "c", XlsxStyle.Text);
        sheet.SetText(1, 5, "b", XlsxStyle.Text);
        sheet.SetText(1, 1, "a", XlsxStyle.Text);

        var refs = XDocument.Parse(Parts(xlsx.Build())["xl/worksheets/sheet1.xml"]).Descendants(Main + "c").Select(c => (string?)c.Attribute("r")).ToList();

        refs.ShouldBe(["A1", "E1", "B3"]);
    }

    [Theory]
    [InlineData(1, "A")]
    [InlineData(26, "Z")]
    [InlineData(27, "AA")]
    [InlineData(52, "AZ")]
    [InlineData(703, "AAA")]
    public void Columns_are_named_like_in_excel(int column, string name) => SimpleXlsx.ColumnName(column).ShouldBe(name);

    [Theory]
    [InlineData("a:b")]
    [InlineData("a/b")]
    [InlineData("a?b")]
    [InlineData("")]
    public void A_sheet_name_with_forbidden_characters_is_refused(string name) => Should.Throw<ArgumentException>(() => new SimpleXlsx().AddSheet(name));

    [Fact]
    public void A_long_sheet_name_is_cut_to_the_31_characters_excel_allows()
    {
        var xlsx = new SimpleXlsx();
        xlsx.AddSheet(new string('x', 40));

        Parts(xlsx.Build())["xl/workbook.xml"].ShouldContain($"name=\"{new string('x', 31)}\"");
    }

    [Fact]
    public void A_character_xml_cannot_hold_does_not_break_the_file()
    {
        var xlsx = new SimpleXlsx();
        xlsx.AddSheet("Blatt").SetText(1, 1, "a\u0001b", XlsxStyle.Text);

        Should.NotThrow(() => XDocument.Parse(Parts(xlsx.Build())["xl/worksheets/sheet1.xml"]));
    }

    // ------------------------------------------------------------------ the expense workbook

    private static ExpenseLine Line(string currency, decimal amount, string category, int day, string description = "x") =>
        new(Guid.NewGuid(), new DateOnly(2026, 12, day), description, category, amount, currency);

    private static string Sheet(byte[] file) => Parts(file)["xl/worksheets/sheet1.xml"];

    private static byte[] Workbook(params ExpenseLine[] lines) =>
        ExpenseWorkbook.Build(new DateOnly(2026, 12, 1), "Anna Springer", "12345", new DateTimeOffset(2026, 12, 31, 10, 0, 0, TimeSpan.Zero), lines, ["Taxi", "Hotel", "Bahn"], ["EUR", "USD"]);

    private static string TextOf(string xml, string reference) => Cell(xml, reference).Descendants(Main + "t").Single().Value;

    [Fact]
    public void The_workbook_names_the_person_and_the_month_and_has_one_column_per_used_kind_of_expense()
    {
        var xml = Sheet(Workbook(Line("EUR", 10, "Bahn", 2), Line("EUR", 20, "Taxi", 3)));

        var all = XDocument.Parse(xml).Descendants(Main + "t").Select(t => t.Value).ToList();
        all.ShouldContain("Anna Springer");
        all.ShouldContain("12345");
        all.ShouldContain("01.12.2026 – 31.12.2026");
        // header row: the kinds in the order of the list (Taxi before Bahn), Hotel is unused and has no column
        var header = XDocument.Parse(xml).Descendants(Main + "row").Single(r => r.Elements(Main + "c").Any(c => c.Descendants(Main + "t").Any(t => t.Value == "Datum")));
        header.Descendants(Main + "t").Select(t => t.Value).ToList().ShouldBe(["Datum", "Beschreibung der Ausgaben", "Taxi", "Bahn", "Währung der Ausgabe", "Gesamt"]);
    }

    [Fact]
    public void An_amount_stands_in_the_column_of_its_kind_and_the_row_adds_up()
    {
        var xml = Sheet(Workbook(Line("EUR", 10.5m, "Bahn", 2, "Zug"), Line("EUR", 20, "Taxi", 3, "Taxi")));

        // data rows start below the head block; find the row with "Zug"
        var row = XDocument.Parse(xml).Descendants(Main + "row").Single(r => r.Descendants(Main + "t").Any(t => t.Value == "Zug"));
        var n = (int)row.Attribute("r")!;
        Cell(xml, $"D{n}").Element(Main + "v")!.Value.ShouldBe("10.5"); // Bahn is the second kind column
        Cell(xml, $"C{n}").Element(Main + "v").ShouldBeNull(); // Taxi: an empty, framed cell
        Cell(xml, $"F{n}").Element(Main + "f")!.Value.ShouldBe($"SUM(C{n}:D{n})");
        Cell(xml, $"F{n}").Element(Main + "v")!.Value.ShouldBe("10.5");
        TextOf(xml, $"E{n}").ShouldBe("EUR");
    }

    [Fact]
    public void The_totals_come_per_currency_with_live_formulas_and_cached_values()
    {
        var xml = Sheet(Workbook(Line("EUR", 10, "Taxi", 2), Line("EUR", 5, "Bahn", 3), Line("USD", 40, "Taxi", 4)));

        var totalRows = XDocument.Parse(xml).Descendants(Main + "row").Where(r => r.Descendants(Main + "t").Any(t => t.Value.StartsWith("Gesamt ", StringComparison.Ordinal))).ToList();
        totalRows.Count.ShouldBe(2);
        var eur = totalRows[0];
        eur.Descendants(Main + "t").First().Value.ShouldBe("Gesamt EUR");
        var formulas = eur.Descendants(Main + "f").Select(f => f.Value).ToList();
        formulas.Count.ShouldBe(3); // Taxi, Bahn, Gesamt
        formulas.ShouldAllBe(f => f.StartsWith("SUMIFS(", StringComparison.Ordinal) && f.Contains("\"EUR\"", StringComparison.Ordinal));
        eur.Descendants(Main + "v").Select(v => v.Value).ToList().ShouldBe(["10", "5", "15"]);
        totalRows[1].Descendants(Main + "v").Select(v => v.Value).ToList().ShouldBe(["40", "0", "40"]);
    }

    [Fact]
    public void A_month_without_entries_gives_a_sheet_that_says_so()
    {
        var xml = Sheet(Workbook());

        XDocument.Parse(xml).Descendants(Main + "t").Select(t => t.Value).ShouldContain("In diesem Monat wurden keine Ausgaben erfasst.");
    }

    [Fact]
    public void The_head_block_names_the_cost_center_only_when_there_is_one()
    {
        var with = ExpenseWorkbook.Build(new DateOnly(2026, 12, 1), "Anna Springer", "12345", DateTimeOffset.UnixEpoch, [], [], ["EUR"], "KST-4711");
        var without = Workbook();

        var texts = XDocument.Parse(Sheet(with)).Descendants(Main + "t").Select(t => t.Value).ToList();
        texts.ShouldContain("Kostenstelle");
        texts.ShouldContain("KST-4711");
        XDocument.Parse(Sheet(without)).Descendants(Main + "t").Select(t => t.Value).ShouldNotContain("Kostenstelle");
    }
}
