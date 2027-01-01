namespace ShopCart.Catalogue.Infrastructure;

internal sealed class CategoryRow
{
    public int Id { get; init; }

    public int? ParentId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public bool IsActive { get; set; }
}

internal sealed class ProductRow
{
    public int Id { get; init; }

    public int CategoryId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public byte LeadTimeDays { get; set; }

    public bool IsActive { get; set; }

    /// <summary>Versión de la fila (ROWVERSION): el panel la devuelve al editar para detectar cambios concurrentes.</summary>
    public byte[] RowVersion { get; init; } = [];
}

internal static class MediaKinds
{
    public const string Image = "Image";
    public const string Video = "Video";
}

internal sealed class ProductImageRow
{
    public int Id { get; init; }

    public int ProductId { get; init; }

    /// <summary>«Image» o «Video» (V0083).</summary>
    public string Kind { get; init; } = MediaKinds.Image;

    public string Url { get; init; } = string.Empty;

    public byte SortOrder { get; init; }

    public bool IsPrimary { get; init; }

    public string? AltText { get; init; }

    // Nula en las imágenes que no se subieron desde el panel
    public string? StorageKey { get; init; }
}

internal sealed class VariantRow
{
    public int Id { get; init; }

    public int ProductId { get; init; }

    public string Sku { get; set; } = string.Empty;

    public decimal Price { get; set; }

    public int OnHandStock { get; init; }

    public int ReservedStock { get; init; }

    public int UnitsPerPack { get; init; }

    /// <summary>La variante del mismo producto que guarda la existencia compartida; nulo si esta guarda la suya.</summary>
    public int? StockVariantId { get; init; }

    /// <summary>La variante que guarda la existencia de esta: ella misma si guarda la suya (columna calculada y persistida, ADR-0031).</summary>
    public int StockHolderId { get; init; }

    public bool IsActive { get; set; }
}

internal sealed class AttributeRow
{
    public int Id { get; init; }

    public string Name { get; init; } = string.Empty;
}

internal sealed class VariantAttributeRow
{
    public int VariantId { get; init; }

    public int AttributeId { get; init; }

    public string Value { get; init; } = string.Empty;
}
