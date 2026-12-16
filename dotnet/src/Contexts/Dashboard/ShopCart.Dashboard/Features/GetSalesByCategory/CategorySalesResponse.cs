namespace ShopCart.Dashboard.Features.GetSalesByCategory;

/// <summary>Lo vendido de una categoría, neto de devoluciones (<c>CategorySales</c> en openapi.yaml). Las unidades descuentan las devueltas.</summary>
public sealed record CategorySalesResponse(int IdCategory, string CategoryName, int Orders, int Units, string Net);
