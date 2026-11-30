using System.Globalization;
using System.Text;

namespace Portal.Core.Pdf;

/// <summary>A column of a table: the header and the width in points.</summary>
public sealed record PdfColumn(string Header, double Width);

/// <summary>
/// A small writer for simple PDF documents (A4, Helvetica, text and tables; no images): enough for a report, and no package needed. Text is flowed from the top
/// of the page down with automatic page breaks; a table repeats its header on every page; every page gets a footer with the page number. Characters of the
/// Latin-1 range and a few typographic ones (€ – — „ “ ” ‘ ’ • …) are written in WinAnsi, anything else becomes a question mark. Everything is ASCII in the file
/// (non-ASCII characters are written as octal escapes), so the file does not depend on any encoding.
/// </summary>
public sealed class SimplePdf
{
    public const double PageWidth = 595.28;
    public const double PageHeight = 841.89;
    public const double Margin = 50;
    public const double ContentWidth = PageWidth - (2 * Margin);

    private const double FooterSpace = 40;
    private const double Leading = 1.25;
    private const double CellPadding = 3;

    private readonly string _title;
    private readonly List<StringBuilder> _pages = [];
    private double _y;

    public SimplePdf(string title)
    {
        _title = title;
        NewPage();
    }

    public int PageCount => _pages.Count;

    private StringBuilder Page => _pages[^1];

    private void NewPage()
    {
        _pages.Add(new StringBuilder());
        _y = PageHeight - Margin;
    }

    private void EnsureSpace(double height)
    {
        if (_y - height < Margin + FooterSpace)
        {
            NewPage();
        }
    }

    /// <summary>Moves down (a gap between blocks).</summary>
    public void Space(double points) => _y -= points;

    /// <summary>A line of text that starts a block (bigger, bold).</summary>
    public void Heading(string text, double size = 16)
    {
        var lines = Wrap(text, ContentWidth, size, bold: true);
        EnsureSpace((lines.Count * size * Leading) + 6);
        foreach (var line in lines)
        {
            WriteLine(line, Margin, size, bold: true);
        }

        _y -= 4;
    }

    /// <summary>A paragraph, wrapped to the width of the page.</summary>
    public void Text(string text, double size = 10, bool bold = false, double gapAfter = 4)
    {
        foreach (var paragraph in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var lines = Wrap(paragraph, ContentWidth, size, bold);
            EnsureSpace(lines.Count * size * Leading);
            foreach (var line in lines)
            {
                WriteLine(line, Margin, size, bold);
            }
        }

        _y -= gapAfter;
    }

    /// <summary>A table with a grey header row (repeated on every page) and thin lines between the rows. Cell text is wrapped inside its column.</summary>
    public void Table(IReadOnlyList<PdfColumn> columns, IReadOnlyList<IReadOnlyList<string>> rows, double size = 9)
    {
        DrawRow(columns, [.. columns.Select(c => c.Header)], size, header: true);
        foreach (var row in rows)
        {
            var height = RowHeight(columns, row, size);
            if (_y - height < Margin + FooterSpace)
            {
                NewPage();
                DrawRow(columns, [.. columns.Select(c => c.Header)], size, header: true);
            }

            DrawRow(columns, row, size, header: false);
        }
    }

    private static double RowHeight(IReadOnlyList<PdfColumn> columns, IReadOnlyList<string> cells, double size)
    {
        var lines = Enumerable.Range(0, columns.Count).Max(i => Wrap(i < cells.Count ? cells[i] : string.Empty, columns[i].Width - (2 * CellPadding), size, bold: false).Count);
        return (Math.Max(lines, 1) * size * Leading) + (2 * CellPadding);
    }

    private void DrawRow(IReadOnlyList<PdfColumn> columns, IReadOnlyList<string> cells, double size, bool header)
    {
        var wrapped = Enumerable.Range(0, columns.Count).Select(i => Wrap(i < cells.Count ? cells[i] : string.Empty, columns[i].Width - (2 * CellPadding), size, header)).ToList();
        var height = (Math.Max(wrapped.Max(w => w.Count), 1) * size * Leading) + (2 * CellPadding);
        EnsureSpace(height);
        var top = _y;
        if (header)
        {
            Page.Append("0.9 g ").Append(Num(Margin)).Append(' ').Append(Num(top - height)).Append(' ').Append(Num(columns.Sum(c => c.Width))).Append(' ').Append(Num(height)).Append(" re f 0 g\n");
        }

        var x = Margin;
        for (var i = 0; i < columns.Count; i++)
        {
            var y = top - CellPadding - size;
            foreach (var line in wrapped[i])
            {
                Put(line, x + CellPadding, y, size, header);
                y -= size * Leading;
            }

            x += columns[i].Width;
        }

        Page.Append("0.6 G 0.4 w ").Append(Num(Margin)).Append(' ').Append(Num(top - height)).Append(" m ").Append(Num(Margin + columns.Sum(c => c.Width))).Append(' ').Append(Num(top - height)).Append(" l S 0 G\n");
        _y = top - height;
    }

    private void WriteLine(string text, double x, double size, bool bold)
    {
        Put(text, x, _y - size, size, bold);
        _y -= size * Leading;
    }

    private void Put(string text, double x, double y, double size, bool bold) =>
        Page.Append("BT /").Append(bold ? "F2" : "F1").Append(' ').Append(Num(size)).Append(" Tf ").Append(Num(x)).Append(' ').Append(Num(y)).Append(" Td (").Append(Escape(text)).Append(") Tj ET\n");

    // ------------------------------------------------------------------ text measuring and wrapping

    /// <summary>The width of a text in points (standard widths of Helvetica and Helvetica-Bold).</summary>
    public static double Measure(string text, double size, bool bold) => text.Sum(c => WidthOf(c, bold)) * size / 1000.0;

    /// <summary>Breaks a text into lines that fit the width; a word longer than a line is cut.</summary>
    public static List<string> Wrap(string text, double width, double size, bool bold)
    {
        var lines = new List<string>();
        var current = new StringBuilder();
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = current.Length == 0 ? word : current + " " + word;
            if (Measure(candidate, size, bold) <= width)
            {
                current.Clear().Append(candidate);
                continue;
            }

            if (current.Length > 0)
            {
                lines.Add(current.ToString());
                current.Clear();
            }

            var rest = word;
            while (Measure(rest, size, bold) > width && rest.Length > 1)
            {
                var cut = rest.Length - 1;
                while (cut > 1 && Measure(rest[..cut], size, bold) > width)
                {
                    cut--;
                }

                lines.Add(rest[..cut]);
                rest = rest[cut..];
            }

            current.Append(rest);
        }

        if (current.Length > 0 || lines.Count == 0)
        {
            lines.Add(current.ToString());
        }

        return lines;
    }

    private static readonly int[] Regular =
    [
        278, 278, 355, 556, 556, 889, 667, 191, 333, 333, 389, 584, 278, 333, 278, 278, 556, 556, 556, 556, 556, 556, 556, 556, 556, 556, 278, 278, 584, 584, 584, 556, 1015, 667, 667, 722, 722, 667, 611,
        778, 722, 278, 500, 667, 556, 833, 722, 778, 667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 278, 278, 278, 469, 556, 333, 556, 556, 500, 556, 556, 278, 556, 556, 222, 222, 500, 222, 833,
        556, 556, 556, 556, 333, 500, 278, 556, 500, 722, 500, 500, 500, 334, 260, 334, 584,
    ];

    private static readonly int[] Bold =
    [
        278, 333, 474, 556, 556, 889, 722, 238, 333, 333, 389, 584, 278, 333, 278, 278, 556, 556, 556, 556, 556, 556, 556, 556, 556, 556, 333, 333, 584, 584, 584, 611, 975, 722, 722, 722, 722, 667, 611,
        778, 722, 278, 556, 722, 611, 833, 722, 778, 667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 333, 278, 333, 584, 556, 333, 556, 611, 556, 611, 556, 333, 611, 611, 278, 278, 556, 278, 889,
        611, 611, 611, 611, 389, 556, 333, 611, 556, 778, 556, 556, 500, 389, 280, 389, 584,
    ];

    private static double WidthOf(char c, bool bold)
    {
        var table = bold ? Bold : Regular;
        if (c is >= ' ' and <= '~')
        {
            return table[c - ' '];
        }

        // letters with diacritics are as wide as their base letter, everything else is an average character
        return c switch
        {
            'ä' or 'à' or 'á' or 'â' => table['a' - ' '],
            'ö' or 'ò' or 'ó' or 'ô' => table['o' - ' '],
            'ü' or 'ù' or 'ú' or 'û' => table['u' - ' '],
            'é' or 'è' or 'ê' or 'ë' => table['e' - ' '],
            'Ä' or 'À' or 'Á' or 'Â' => table['A' - ' '],
            'Ö' or 'Ò' or 'Ó' or 'Ô' => table['O' - ' '],
            'Ü' or 'Ù' or 'Ú' or 'Û' => table['U' - ' '],
            'ß' => bold ? 611 : 611,
            _ => 556,
        };
    }

    // ------------------------------------------------------------------ the file

    private static string Num(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>Text for a string in a content stream: WinAnsi codes, backslash, brackets and everything non-ASCII as octal escapes.</summary>
    internal static string Escape(string text)
    {
        var builder = new StringBuilder();
        foreach (var c in text)
        {
            var code = ToWinAnsi(c);
            if (code is '\\' or '(' or ')')
            {
                builder.Append('\\').Append(code);
            }
            else if (code is >= (char)32 and <= (char)126)
            {
                builder.Append(code);
            }
            else
            {
                builder.Append('\\').Append(Convert.ToString(code, 8).PadLeft(3, '0'));
            }
        }

        return builder.ToString();
    }

    private static char ToWinAnsi(char c) => c switch
    {
        '€' => (char)0x80,
        '…' => (char)0x85,
        '‘' => (char)0x91,
        '’' => (char)0x92,
        '“' => (char)0x93,
        '”' => (char)0x94,
        '„' => (char)0x84,
        '•' => (char)0x95,
        '–' => (char)0x96,
        '—' => (char)0x97,
        '✓' => '+',
        '✗' => 'x',
        >= ' ' and <= '~' => c,
        >= (char)0xA0 and <= (char)0xFF => c,
        _ => '?',
    };

    /// <summary>The finished file. Every page gets "Seite x von y" at the bottom, with <paramref name="footer"/> on the left.</summary>
    public byte[] Build(string footer = "")
    {
        var total = _pages.Count;
        var content = _pages.Select((p, i) => new StringBuilder(p.ToString())
            .Append("0.4 g BT /F1 8 Tf ").Append(Num(Margin)).Append(" 28 Td (").Append(Escape(footer)).Append(") Tj ET\n")
            .Append("BT /F1 8 Tf ").Append(Num(PageWidth - Margin - 60)).Append(" 28 Td (").Append(Escape($"Seite {i + 1} von {total}")).Append(") Tj ET 0 g\n").ToString()).ToList();

        // objects: 1 catalog, 2 pages, 3 and 4 fonts, 5 info, then a page and its content for every page
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Kids [{string.Join(' ', Enumerable.Range(0, total).Select(i => $"{6 + (2 * i)} 0 R"))}] /Count {total} >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>",
            $"<< /Title ({Escape(_title)}) /Producer (NewWorld Portal) >>",
        };
        for (var i = 0; i < total; i++)
        {
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {Num(PageWidth)} {Num(PageHeight)}] /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents {7 + (2 * i)} 0 R >>");
            objects.Add($"<< /Length {content[i].Length} >>\nstream\n{content[i]}endstream");
        }

        var file = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(file.Length);
            file.Append(i + 1).Append(" 0 obj\n").Append(objects[i]).Append("\nendobj\n");
        }

        var xref = file.Length;
        file.Append("xref\n0 ").Append(objects.Count + 1).Append("\n0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            file.Append(offset.ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
        }

        file.Append("trailer\n<< /Size ").Append(objects.Count + 1).Append(" /Root 1 0 R /Info 5 0 R >>\nstartxref\n").Append(xref).Append("\n%%EOF\n");
        return Encoding.ASCII.GetBytes(file.ToString());
    }
}
