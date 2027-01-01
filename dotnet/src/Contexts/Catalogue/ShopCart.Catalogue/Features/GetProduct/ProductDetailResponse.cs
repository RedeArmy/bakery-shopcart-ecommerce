using System.Text.Json.Serialization;

namespace ShopCart.Catalogue.Features.GetProduct;

/// <summary>Un producto con sus imágenes y variantes (<c>ProductDetail</c> en openapi.yaml).</summary>
public sealed record ProductDetailResponse(
    int IdProduct,
    int IdCategory,
    string CategoryName,
    string Name,
    string? Description,
    int LeadTimeDays,
    bool IsActive,
    byte[] RowVer,
    IReadOnlyList<ProductImageResponse> Images,
    IReadOnlyList<VariantResponse> Variants,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ProductVideoResponse>? Videos = null);

/// <summary>Un video del producto con su portada (ADR-0053). Sin videos el campo no se envía.</summary>
public sealed record ProductVideoResponse(int IdProductVideo, string Url, string PosterUrl,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AltText);

public sealed record ProductImageResponse(int IdProductImage, string Url, int SortOrder, bool IsPrimary,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? AltText);

/// <summary>
/// Una presentación del producto. Las existencias se miden en unidades y las comparten las variantes que toman del mismo
/// <c>IdStockHolder</c>; <c>Available</c> son paquetes de esta variante (ADR-0031). Sin atributos el campo no se envía.
/// </summary>
public sealed record VariantResponse(
    int IdVariant,
    string Sku,
    string Price,
    int UnitsPerPack,
    int IdStockHolder,
    int OnHandStock,
    int OnHandPacks,
    int LooseUnits,
    int Available,
    bool IsActive,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<VariantAttributeResponse>? Attributes);

public sealed record VariantAttributeResponse(string Name, string Value);
