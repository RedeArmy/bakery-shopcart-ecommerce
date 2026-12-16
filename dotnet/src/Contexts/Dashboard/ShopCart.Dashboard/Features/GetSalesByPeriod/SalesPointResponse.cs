namespace ShopCart.Dashboard.Features.GetSalesByPeriod;

/// <summary>Un periodo del reporte de ventas (<c>SalesPoint</c> en openapi.yaml): el primer día del periodo y sus importes.</summary>
public sealed record SalesPointResponse(string PeriodStart, int Orders, string Gross, string Returned, string Net, string AverageTicket);
