namespace ShopCart.Dashboard.Features.GetSummary;

/// <summary>Las cifras de cabecera del rango. Los tres últimos contadores describen el momento actual y no dependen del rango.</summary>
public sealed record SummaryResponse(
    string FromDate,
    string ToDate,
    int Orders,
    string Gross,
    string Returned,
    string Net,
    string AverageTicket,
    int PendingPaymentOrders,
    int DepositsUnderReview,
    int AbandonedCarts);
