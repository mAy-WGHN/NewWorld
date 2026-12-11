using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Portal.Core.Xlsx;

/// <summary>The cell styles of <see cref="SimpleXlsx"/> (the index is the position in <c>cellXfs</c> of the styles part).</summary>
public enum XlsxStyle
{
    Default = 0,

    /// <summary>White bold text on a black bar.</summary>
    Title = 1,

    /// <summary>Italic, right aligned (the label of a value).</summary>
    Label = 2,

    /// <summary>Framed text (a value of the head block).</summary>
    Value = 3,

    /// <summary>White bold text on dark grey, centred, wrapped (the header of a table).</summary>
    Header = 4,

    /// <summary>Framed text, wrapped, top aligned.</summary>
    Text = 5,

    /// <summary>Framed date.</summary>
    Date = 6,

    /// <summary>Framed number with two decimals.</summary>
    Money = 7,

    /// <summary>Bold on light grey, framed (the label of a total).</summary>
    TotalLabel = 8,

    /// <summary>Bold on light grey, framed, two decimals.</summary>
    TotalMoney = 9,
}

/// <summary>One worksheet: cells by row and column (both 1-based), column widths.</summary>
public sealed class XlsxSheet
{
    internal enum Kind { Text, Number, Date, Formula, Blank }

    internal sealed record Cell(Kind Kind, string? Text, decimal Number, XlsxStyle Style);

    internal SortedDictionary<(int Row, int Column), Cell> Cells { get; } = [];

    internal SortedDictionary<int, double> Widths { get; } = [];

    public XlsxSheet(string name) => Name = name;

    public string Name { get; }

    public void SetText(int row, int column, string text, XlsxStyle style) => Cells[(row, column)] = new(Kind.Text, text, 0, style);

    public void SetNumber(int row, int column, decimal value, XlsxStyle style) => Cells[(row, column)] = new(Kind.Number, null, value, style);

    public void SetDate(int row, int column, DateOnly date, XlsxStyle style) =>
        Cells[(row, column)] = new(Kind.Date, null, date.DayNumber - new DateOnly(1899, 12, 30).DayNumber, style);

    /// <summary>A formula (without the leading "=") with the value it has now, so that readers that do not calculate (previews) show it too.</summary>
    public void SetFormula(int row, int column, string formula, decimal cachedValue, XlsxStyle style) => Cells[(row, column)] = new(Kind.Formula, formula, cachedValue, style);

    /// <summary>An empty cell with a style (for a bar or a frame).</summary>
    public void SetBlank(int row, int column, XlsxStyle style) => Cells[(row, column)] = new(Kind.Blank, null, 0, style);

    /// <summary>The width of a column in characters.</summary>
    public void SetColumnWidth(int column, double width) => Widths[column] = width;
}

/// <summary>
/// A small writer for Excel files (.xlsx; text, numbers, dates, formulas, a few styles, column widths), no package needed: an xlsx file is a zip of XML parts.
/// Strings are written inline, numbers with an invariant culture, characters XML cannot hold are dropped.
/// </summary>
public sealed class SimpleXlsx
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private const int MaxSheetName = 31;
    private readonly List<XlsxSheet> _sheets = [];

    public XlsxSheet AddSheet(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(['[', ']', ':', '*', '?', '/', '\\']) >= 0)
        {
            throw new ArgumentException("The name of a sheet must not be empty or contain [ ] : * ? / \\.", nameof(name));
        }

        var sheet = new XlsxSheet(name.Length > MaxSheetName ? name[..MaxSheetName] : name);
        _sheets.Add(sheet);
        return sheet;
    }

    /// <summary>The name of a column (1 = A, 27 = AA).</summary>
    public static string ColumnName(int column)
    {
        var name = new StringBuilder();
        for (var n = column; n > 0; n = (n - 1) / 26)
        {
            name.Insert(0, (char)('A' + ((n - 1) % 26)));
        }

        return name.ToString();
    }

    public static string Reference(int row, int column) => ColumnName(column) + row.ToString(CultureInfo.InvariantCulture);

    public byte[] Build()
    {
        if (_sheets.Count == 0)
        {
            throw new InvalidOperationException("A workbook needs at least one sheet.");
        }

        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "[Content_Types].xml", ContentTypes());
            Add(zip, "_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
            Add(zip, "xl/workbook.xml", Workbook());
            Add(zip, "xl/_rels/workbook.xml.rels", WorkbookRelations());
            Add(zip, "xl/styles.xml", Styles);
            for (var i = 0; i < _sheets.Count; i++)
            {
                Add(zip, $"xl/worksheets/sheet{i + 1}.xml", Sheet(_sheets[i]));
            }
        }

        return stream.ToArray();
    }

    private static void Add(ZipArchive zip, string path, string content)
    {
        var entry = zip.CreateEntry(path, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }

    private string ContentTypes()
    {
        var builder = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">")
            .Append("<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/>")
            .Append("<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>")
            .Append("<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>");
        for (var i = 0; i < _sheets.Count; i++)
        {
            builder.Append(CultureInfo.InvariantCulture, $"<Override PartName=\"/xl/worksheets/sheet{i + 1}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
        }

        return builder.Append("</Types>").ToString();
    }

    private string Workbook()
    {
        var builder = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets>");
        for (var i = 0; i < _sheets.Count; i++)
        {
            builder.Append(CultureInfo.InvariantCulture, $"<sheet name=\"{Escape(_sheets[i].Name)}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>");
        }

        return builder.Append("</sheets></workbook>").ToString();
    }

    private string WorkbookRelations()
    {
        var builder = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
        for (var i = 0; i < _sheets.Count; i++)
        {
            builder.Append(CultureInfo.InvariantCulture, $"<Relationship Id=\"rId{i + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>");
        }

        return builder.Append(CultureInfo.InvariantCulture, $"<Relationship Id=\"rId{_sheets.Count + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/></Relationships>").ToString();
    }

    private static string Sheet(XlsxSheet sheet)
    {
        var builder = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">");
        if (sheet.Widths.Count > 0)
        {
            builder.Append("<cols>");
            foreach (var (column, width) in sheet.Widths)
            {
                builder.Append(CultureInfo.InvariantCulture, $"<col min=\"{column}\" max=\"{column}\" width=\"{Number(width)}\" customWidth=\"1\"/>");
            }

            builder.Append("</cols>");
        }

        builder.Append("<sheetData>");
        foreach (var row in sheet.Cells.GroupBy(c => c.Key.Row))
        {
            builder.Append(CultureInfo.InvariantCulture, $"<row r=\"{row.Key}\">");
            foreach (var ((_, column), cell) in row)
            {
                var reference = Reference(row.Key, column);
                var style = (int)cell.Style;
                switch (cell.Kind)
                {
                    case XlsxSheet.Kind.Text:
                        builder.Append(CultureInfo.InvariantCulture, $"<c r=\"{reference}\" s=\"{style}\" t=\"inlineStr\"><is><t xml:space=\"preserve\">{Escape(cell.Text!)}</t></is></c>");
                        break;
                    case XlsxSheet.Kind.Number:
                    case XlsxSheet.Kind.Date:
                        builder.Append(CultureInfo.InvariantCulture, $"<c r=\"{reference}\" s=\"{style}\"><v>{Number(cell.Number)}</v></c>");
                        break;
                    case XlsxSheet.Kind.Formula:
                        builder.Append(CultureInfo.InvariantCulture, $"<c r=\"{reference}\" s=\"{style}\"><f>{Escape(cell.Text!)}</f><v>{Number(cell.Number)}</v></c>");
                        break;
                    default:
                        builder.Append(CultureInfo.InvariantCulture, $"<c r=\"{reference}\" s=\"{style}\"/>");
                        break;
                }
            }

            builder.Append("</row>");
        }

        return builder.Append("</sheetData></worksheet>").ToString();
    }

    private static string Number(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Number(double value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>XML text: the five special characters escaped, characters XML 1.0 cannot hold dropped.</summary>
    private static string Escape(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c < ' ' && c is not ('\t' or '\n' or '\r'))
            {
                continue;
            }

            builder.Append(c switch { '&' => "&amp;", '<' => "&lt;", '>' => "&gt;", '"' => "&quot;", '\'' => "&apos;", _ => c.ToString() });
        }

        return builder.ToString();
    }

    // fonts: 0 normal, 1 bold, 2 bold white, 3 italic, 4 bold white 16; fills: 0 none, 1 gray125 (required), 2 dark grey, 3 light grey, 4 black; borders: 0 none, 1 thin light grey
    private const string Styles =
        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">"
        + "<fonts count=\"5\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><color rgb=\"FFFFFFFF\"/><name val=\"Calibri\"/></font>"
        + "<font><i/><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"16\"/><color rgb=\"FFFFFFFF\"/><name val=\"Calibri\"/></font></fonts>"
        + "<fills count=\"5\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill>"
        + "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF4F4F4F\"/><bgColor indexed=\"64\"/></patternFill></fill>"
        + "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFB3B3B3\"/><bgColor indexed=\"64\"/></patternFill></fill>"
        + "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF000000\"/><bgColor indexed=\"64\"/></patternFill></fill></fills>"
        + "<borders count=\"2\"><border><left/><right/><top/><bottom/><diagonal/></border>"
        + "<border><left style=\"thin\"><color rgb=\"FFC8C8C8\"/></left><right style=\"thin\"><color rgb=\"FFC8C8C8\"/></right><top style=\"thin\"><color rgb=\"FFC8C8C8\"/></top><bottom style=\"thin\"><color rgb=\"FFC8C8C8\"/></bottom><diagonal/></border></borders>"
        + "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>"
        + "<cellXfs count=\"10\">"
        + "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>"
        + "<xf numFmtId=\"0\" fontId=\"4\" fillId=\"4\" borderId=\"0\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\"/></xf>"
        + "<xf numFmtId=\"0\" fontId=\"3\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\" applyAlignment=\"1\"><alignment horizontal=\"right\"/></xf>"
        + "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"1\" xfId=\"0\" applyBorder=\"1\"/>"
        + "<xf numFmtId=\"0\" fontId=\"2\" fillId=\"2\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" vertical=\"center\" wrapText=\"1\"/></xf>"
        + "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"1\" xfId=\"0\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"top\" wrapText=\"1\"/></xf>"
        + "<xf numFmtId=\"14\" fontId=\"0\" fillId=\"0\" borderId=\"1\" xfId=\"0\" applyNumberFormat=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"left\" vertical=\"top\"/></xf>"
        + "<xf numFmtId=\"4\" fontId=\"0\" fillId=\"0\" borderId=\"1\" xfId=\"0\" applyNumberFormat=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"top\"/></xf>"
        + "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"3\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\"/>"
        + "<xf numFmtId=\"4\" fontId=\"1\" fillId=\"3\" borderId=\"1\" xfId=\"0\" applyNumberFormat=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\"/>"
        + "</cellXfs><cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles></styleSheet>";
}
