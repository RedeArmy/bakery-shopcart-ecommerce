// Palabras del formato PDF y textos en español del documento
// cspell:disable
using System.Globalization;
using System.IO.Compression;
using System.Text;
using ShopCart.Dashboard.Domain;

namespace ShopCart.Dashboard.Infrastructure.ReportFiles;

/// <summary>Documento PDF (1.4) con las tablas del reporte, escrito a mano con las fuentes estándar Helvetica: sin dependencias.</summary>
internal static class PdfWriter
{
    // Hoja A4 vertical, en puntos (1 pt = 1/72 de pulgada), con el origen abajo a la izquierda
    private const double PageWidth = 595;
    private const double PageHeight = 842;
    private const double Margin = 40;
    private const double Bottom = 60;
    private const double RowHeight = 16;
    private const int BodySize = 10;
    private const double CellPadding = 4;

    public static byte[] Write(Report report)
    {
        var pages = Lay(report);
        var objects = new List<byte[]>
        {
            Ascii("<< /Type /Catalog /Pages 2 0 R >>"), // spelling-ignore: a name of the PDF format
            Array.Empty<byte>(), // el árbol de páginas se completa abajo, cuando se conocen los identificadores
            Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"),
            Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>"),
        };
        var pageIds = new List<int>();
        for (var index = 0; index < pages.Count; index++)
        {
            var stream = Deflate(Encoding.Latin1.GetBytes(Content(pages[index], index + 1, pages.Count)));
            objects.Add([.. Ascii($"<< /Length {stream.Length} /Filter /FlateDecode >>\nstream\n"), .. stream, .. Ascii("\nendstream")]);
            objects.Add(Ascii(string.Create(CultureInfo.InvariantCulture,
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {PageWidth} {PageHeight}] /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents {objects.Count} 0 R >>")));
            pageIds.Add(objects.Count);
        }

        objects[1] = Ascii($"<< /Type /Pages /Kids [{string.Join(' ', pageIds.Select(id => $"{id} 0 R"))}] /Count {pageIds.Count} >>");

        using var output = new MemoryStream();
        output.Write(Ascii("%PDF-1.4\n"));
        var offsets = new List<long>();
        for (var index = 0; index < objects.Count; index++)
        {
            offsets.Add(output.Position);
            output.Write(Ascii($"{index + 1} 0 obj\n"));
            output.Write(objects[index]);
            output.Write(Ascii("\nendobj\n"));
        }

        var start = output.Position;
        output.Write(Ascii($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n"));
        foreach (var offset in offsets)
        {
            output.Write(Ascii(string.Create(CultureInfo.InvariantCulture, $"{offset:D10} 00000 n \n")));
        }

        output.Write(Ascii($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{start}\n%%EOF\n"));
        return output.ToArray();
    }

    private static byte[] Ascii(string text) => Encoding.Latin1.GetBytes(text);

    private static byte[] Deflate(byte[] content)
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(content);
        }

        return output.ToArray();
    }

    // Anchos de Helvetica (por mil) de lo que más aparece: dígitos, separadores y la Q; el resto usa un promedio
    private static int GlyphWidth(Rune character) => character.Value switch
    {
        >= '0' and <= '9' => 556,
        '.' or ',' or ' ' or ':' or '·' => 278,
        'Q' => 778,
        >= 'A' and <= 'Z' => 667,
        _ => 520,
    };

    private static double WidthOf(string text, int size) => text.EnumerateRunes().Sum(GlyphWidth) * size / 1000.0;

    // Un importe como se lee en una hoja: «Q 1,234.50»
    private static string Display(ReportColumn column, string value)
    {
        if (column.Kind != ColumnKind.Money || !decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount))
        {
            return value;
        }

        var sign = amount < 0 ? "-" : string.Empty;
        return $"{sign}Q {Math.Abs(amount).ToString("#,##0.00", CultureInfo.InvariantCulture)}";
    }

    // Cada columna pide lo que necesita su contenido: si todas caben, lo que sobra se reparte en proporción; si no, las cortas
    // conservan lo que piden y la sobrante se reparte entre las largas, que son las que se recortan
    private static double[] ColumnWidths(ReportSection section, double available)
    {
        var wanted = section.Columns
            .Select((column, index) => section.Rows.Select(row => WidthOf(Display(column, row[index]), BodySize))
                .Append(WidthOf(column.Title, BodySize)).Max() + (CellPadding * 2))
            .ToArray();
        var total = wanted.Sum();
        if (total <= available)
        {
            return [.. wanted.Select(width => width * available / total)];
        }

        var widths = new double[wanted.Length];
        var remaining = available;
        var order = wanted.Select((width, index) => (width, index)).OrderBy(column => column.width).ToList();
        for (var position = 0; position < order.Count; position++)
        {
            var (width, index) = order[position];
            widths[index] = Math.Min(width, remaining / (order.Count - position));
            remaining -= widths[index];
        }

        return widths;
    }

    private static List<Page> Lay(Report report)
    {
        var layout = new Layout();
        layout.Text(report.Title, 18, bold: true);
        layout.Text(report.Subtitle, 11, bold: false);
        layout.Text($"Generado: {report.GeneratedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC", 9, bold: false);

        foreach (var section in report.Sections)
        {
            layout.Gap(14);
            layout.Ensure((RowHeight * 3) + 20);
            layout.Text(section.Name, 13, bold: true);
            layout.Gap(4);
            var widths = ColumnWidths(section, PageWidth - (Margin * 2));
            var titles = section.Columns.Select(column => column.Title).ToList();
            layout.Row(section, widths, titles, header: true);
            if (section.Rows.Count == 0)
            {
                layout.Text("Sin datos en el período.", BodySize, bold: false);
            }

            foreach (var values in section.Rows)
            {
                if (layout.Ensure(RowHeight))
                {
                    layout.Row(section, widths, titles, header: true);
                }

                layout.Row(section, widths, values, header: false);
            }
        }

        return layout.Pages;
    }

    // El texto como lo entiende PDF con la codificación WinAnsi (Latin-1): lo que no cabe en ella se cambia por «?»
    private static string Literal(string text)
    {
        var escaped = new StringBuilder("(");
        foreach (var shown in text.EnumerateRunes().Select(character => character.Value > 255 ? '?' : (char)character.Value))
        {
            if (shown is '\\' or '(' or ')')
            {
                escaped.Append('\\');
            }

            escaped.Append(shown);
        }

        return escaped.Append(')').ToString();
    }

    private static string Number(double value) => value.ToString("F2", CultureInfo.InvariantCulture);

    private static string Content(Page page, int number, int total)
    {
        var content = page.Bands
            .Select(band => $"0.94 0.90 0.85 rg {Number(band.X)} {Number(band.Y)} {Number(band.Width)} {Number(band.Height)} re f 0 g")
            .ToList();
        var footer = new Line($"Página {number} de {total}", PageWidth - Margin, 30, 9, Bold: false, RightAligned: true);
        content.AddRange(page.Lines.Append(footer).Select(line =>
        {
            var x = line.RightAligned ? line.X - WidthOf(line.Text, line.Size) : line.X;
            return $"BT /{(line.Bold ? "F2" : "F1")} {line.Size} Tf {Number(x)} {Number(line.Y)} Td {Literal(line.Text)} Tj ET";
        }));
        return string.Join('\n', content);
    }

    /// <summary>Una línea ya colocada: su texto, dónde empieza (o termina, si va a la derecha) y cómo se dibuja.</summary>
    private sealed record Line(string Text, double X, double Y, int Size, bool Bold, bool RightAligned);

    private sealed record Band(double X, double Y, double Width, double Height);

    private sealed record Page(List<Line> Lines, List<Band> Bands);

    private sealed class Layout
    {
        private double _y;

        public Layout() => NewPage();

        public List<Page> Pages { get; } = [];

        private void NewPage()
        {
            Pages.Add(new Page([], []));
            _y = PageHeight - Margin;
        }

        /// <summary>Pasa a otra hoja si lo que sigue no cabe. Devuelve si hubo salto.</summary>
        public bool Ensure(double height)
        {
            if (_y - height >= Bottom)
            {
                return false;
            }

            NewPage();
            return true;
        }

        public void Gap(double height) => _y -= height;

        public void Text(string text, int size, bool bold)
        {
            _y -= size + 4;
            Pages[^1].Lines.Add(new Line(text, Margin, _y, size, bold, RightAligned: false));
        }

        // Recorta con «...» un texto que no cabe en el ancho dado
        private static string Fit(string text, double width, int size)
        {
            if (WidthOf(text, size) <= width)
            {
                return text;
            }

            var cut = text;
            while (cut.Length > 1 && WidthOf($"{cut}...", size) > width)
            {
                cut = cut[..^1];
            }

            return $"{cut}...";
        }

        public void Row(ReportSection section, double[] widths, IReadOnlyList<string> values, bool header)
        {
            _y -= RowHeight;
            if (header)
            {
                Pages[^1].Bands.Add(new Band(Margin, _y - 4, PageWidth - (Margin * 2), RowHeight));
            }

            var x = Margin;
            for (var index = 0; index < section.Columns.Count; index++)
            {
                var column = section.Columns[index];
                var width = widths[index];
                var shown = Fit(Display(column, values[index]), width - (CellPadding * 2), BodySize);
                var right = column.Kind != ColumnKind.Text;
                Pages[^1].Lines.Add(new Line(shown, right ? x + width - CellPadding : x + CellPadding, _y, BodySize, header, right));
                x += width;
            }
        }
    }
}
