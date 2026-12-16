namespace ShopCart.Dashboard.Features.GetTopProducts;

/// <summary>Un producto de los más vendidos (<c>TopProduct</c> en openapi.yaml): las unidades descuentan las devueltas.</summary>
public sealed record TopProductResponse(int Position, int IdProduct, string ProductName, int Units, string Net);
