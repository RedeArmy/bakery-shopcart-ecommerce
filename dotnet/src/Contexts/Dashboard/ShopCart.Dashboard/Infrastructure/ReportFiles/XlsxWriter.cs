// cspell:ignore Fmts Calibri rels
using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using ShopCart.Dashboard.Domain;

namespace ShopCart.Dashboard.Infrastructure.ReportFiles;

/// <summary>
/// Libro de Excel (.xlsx): una hoja por tabla del reporte, con los importes y los enteros como números. Es un ZIP con una decena de
/// archivos XML, escritos a mano para no agregar una dependencia.
/// </summary>
internal static class XlsxWriter
{
    private const string Xml = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n";
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Relations = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string Package = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string SheetType = "application/vnd.openxmlformats-officedocument.spreadsheetml";

    // Estilos: 0 normal, 1 encabezado, 2 importe con formato de moneda, 3 entero, 4 título
    // spelling-ignore-start: the XML of the format spells gray and color the American way
    private const string Styles = Xml + "<styleSheet xmlns=\"" + Main + "\">" + """
        <numFmts count="1"><numFmt numFmtId="164" formatCode="&quot;Q&quot;#,##0.00"/></numFmts>
        <fonts count="3"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="14"/><name val="Calibri"/></font></fonts>
        <fills count="3"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill><fill><patternFill patternType="solid"><fgColor rgb="FFEFE6DA"/><bgColor indexed="64"/></patternFill></fill></fills>
        <borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders>
        <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
        <cellXfs count="5">
        <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>
        <xf numFmtId="0" fontId="1" fillId="2" borderId="0" xfId="0" applyFont="1" applyFill="1"/>
        <xf numFmtId="164" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>
        <xf numFmtId="1" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>
        <xf numFmtId="0" fontId="2" fillId="0" borderId="0" xfId="0" applyFont="1"/>
        </cellXfs>
        <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
        </styleSheet>
        """;
    // spelling-ignore-end

    public static byte[] Write(Report report)
    {
        var sections = report.Sections;
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, report, "[Content_Types].xml", ContentTypes(sections.Count));
            Add(zip, report, "_rels/.rels",
                $"{Xml}<Relationships xmlns=\"{Package}\"><Relationship Id=\"rId1\" Type=\"{Relations}/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
            Add(zip, report, "xl/workbook.xml", Workbook(sections));
            Add(zip, report, "xl/_rels/workbook.xml.rels", WorkbookRelationships(sections.Count));
            Add(zip, report, "xl/styles.xml", Styles);
            for (var index = 0; index < sections.Count; index++)
            {
                Add(zip, report, $"xl/worksheets/sheet{index + 1}.xml", Sheet(sections[index], report));
            }
        }

        return output.ToArray();
    }

    private static void Add(ZipArchive zip, Report report, string name, string content)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        entry.LastWriteTime = report.GeneratedAt;
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }

    // Los caracteres de control no existen en XML 1.0; el resto se escapa
    private static string Escape(string value) =>
        SecurityElement.Escape(string.Concat(value.Where(character => character >= ' ' || character is '\t' or '\n' or '\r')));

    /// <summary>A, B, … Z, AA: la letra de una columna (la primera es 0).</summary>
    private static string ColumnName(int index)
    {
        var name = new StringBuilder();
        for (var k = index + 1; k > 0; k = (k - 1) / 26)
        {
            name.Insert(0, (char)('A' + ((k - 1) % 26)));
        }

        return name.ToString();
    }

    private static string TextCell(string reference, string value, int style) =>
        $"<c r=\"{reference}\" t=\"inlineStr\" s=\"{style}\"><is><t xml:space=\"preserve\">{Escape(value)}</t></is></c>";

    // Un valor de una columna de importes o de enteros va como número; si no se lee como tal, queda como texto
    private static string ValueCell(string reference, string value, ReportColumn column)
    {
        if (column.Kind == ColumnKind.Text || !decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var number))
        {
            return TextCell(reference, value, 0);
        }

        var style = column.Kind == ColumnKind.Money ? 2 : 3;
        return string.Create(CultureInfo.InvariantCulture, $"<c r=\"{reference}\" s=\"{style}\"><v>{number}</v></c>");
    }

    private static string ColumnWidths(ReportSection section) =>
        string.Concat(section.Columns.Select((column, index) =>
        {
            var longest = section.Rows.Select(row => row[index].Length).Append(column.Title.Length).Max();
            var width = Math.Clamp(longest + 4, 12, 50);
            return $"<col min=\"{index + 1}\" max=\"{index + 1}\" width=\"{width}\" customWidth=\"1\"/>";
        }));

    private static string Sheet(ReportSection section, Report report)
    {
        var rows = new StringBuilder()
            .Append("<row r=\"1\">").Append(TextCell("A1", $"{report.Title} · {section.Name}", 4)).Append("</row>")
            .Append("<row r=\"2\">").Append(TextCell("A2", report.Subtitle, 0)).Append("</row>")
            .Append("<row r=\"4\">")
            .AppendJoin(string.Empty, section.Columns.Select((column, index) => TextCell($"{ColumnName(index)}4", column.Title, 1)))
            .Append("</row>");
        for (var index = 0; index < section.Rows.Count; index++)
        {
            var number = index + 5;
            var values = section.Rows[index];
            rows.Append(CultureInfo.InvariantCulture, $"<row r=\"{number}\">")
                .AppendJoin(string.Empty, section.Columns.Select((column, at) => ValueCell($"{ColumnName(at)}{number}", values[at], column)))
                .Append("</row>");
        }

        return $"{Xml}<worksheet xmlns=\"{Main}\"><cols>{ColumnWidths(section)}</cols><sheetData>{rows}</sheetData></worksheet>";
    }

    private static string ContentTypes(int sheets) =>
        $"{Xml}<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"{SheetType}.sheet.main+xml\"/><Override PartName=\"/xl/styles.xml\" ContentType=\"{SheetType}.styles+xml\"/>"
        + string.Concat(Enumerable.Range(1, sheets).Select(number =>
            $"<Override PartName=\"/xl/worksheets/sheet{number}.xml\" ContentType=\"{SheetType}.worksheet+xml\"/>"))
        + "</Types>";

    private static string Workbook(IReadOnlyList<ReportSection> sections) =>
        $"{Xml}<workbook xmlns=\"{Main}\" xmlns:r=\"{Relations}\"><sheets>"
        + string.Concat(sections.Select((section, index) =>
            $"<sheet name=\"{Escape(section.Name[..Math.Min(section.Name.Length, 31)])}\" sheetId=\"{index + 1}\" r:id=\"rId{index + 1}\"/>"))
        + "</sheets></workbook>";

    private static string WorkbookRelationships(int sheets) =>
        $"{Xml}<Relationships xmlns=\"{Package}\">"
        + string.Concat(Enumerable.Range(1, sheets).Select(number =>
            $"<Relationship Id=\"rId{number}\" Type=\"{Relations}/worksheet\" Target=\"worksheets/sheet{number}.xml\"/>"))
        + $"<Relationship Id=\"rId{sheets + 1}\" Type=\"{Relations}/styles\" Target=\"styles.xml\"/></Relationships>";
}
