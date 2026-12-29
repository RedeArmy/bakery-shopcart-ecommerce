namespace ShopCart.Dashboard.Domain;

/// <summary>Lo que dice una columna: cómo se alinea y cómo se escribe su valor (un importe es un número con formato de moneda).</summary>
internal enum ColumnKind
{
    Text,
    Integer,
    Money,
}

internal sealed record ReportColumn(string Title, ColumnKind Kind);

/// <summary>Una tabla del reporte. Los valores van como los responde la API: texto, y los importes con dos decimales (ADR-0020).</summary>
internal sealed record ReportSection(string Name, IReadOnlyList<ReportColumn> Columns, IReadOnlyList<IReadOnlyList<string>> Rows);

/// <summary>El reporte ya armado, listo para escribirse en cualquier formato.</summary>
internal sealed record Report(string Title, string Subtitle, DateTimeOffset GeneratedAt, IReadOnlyList<ReportSection> Sections);
