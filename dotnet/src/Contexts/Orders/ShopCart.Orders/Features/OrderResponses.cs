using System.Globalization;
using System.Text.Json.Serialization;

namespace ShopCart.Orders.Features;

public sealed record OrderSummaryResponse(
    int IdOrder,
    string OrderNumber,
    int IdUser,
    string CustomerName,
    string CustomerEmail,
    int IdOrderStatus,
    string StatusName,
    string? PaymentStatusName,
    string Total,
    int? ItemCount,
    string CreatedAt,
    string? PaidAt,
    string RequestedDeliveryDate);

// En las líneas y en los historiales un valor nulo no se escribe, como hacía el FOR JSON PATH de los procedimientos
public sealed record OrderLineResponse(
    int IdOrderLine,
    int IdVariant,
    string Sku,
    string ProductName,
    string Attributes,
    int Quantity,
    string UnitPrice,
    string LineDiscount,
    string LineTotal,
    int ReturnedQuantity,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Inscription);

public sealed record OrderHistoryResponse(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? IdPreviousStatus,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? IdNewStatus,
    string NewStatusName,
    string CreatedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Comment);

public sealed record OrderDetailResponse(
    int IdOrder,
    string OrderNumber,
    int IdUser,
    string CustomerName,
    string CustomerEmail,
    int IdOrderStatus,
    string StatusName,
    string? PaymentStatusName,
    string? CouponCode,
    string? DeliveryRecipient,
    string? DeliveryPhone,
    string? DeliveryLine1,
    string? DeliveryMunicipality,
    string? DeliveryDepartment,
    string RequestedDeliveryDate,
    string FulfilmentType,
    int? IdBranch,
    string? PickupBranchName,
    string? PickupBranchAddress,
    string? DeliveryNotes,
    string Subtotal,
    string Discount,
    string Shipping,
    string Total,
    string TaxableBase,
    string Vat,
    string CreatedAt,
    string? PaidAt,
    IReadOnlyList<OrderLineResponse> Lines,
    IReadOnlyList<OrderHistoryResponse> History,
    IReadOnlyList<string> AllowedActions,
    IReadOnlyList<string> OperatorOnlyActions);

public sealed record OrderTrackingResponse(
    string OrderNumber,
    string StatusName,
    string? PaymentStatusName,
    string CreatedAt,
    string RequestedDeliveryDate,
    string FulfilmentType,
    string? PickupBranchName,
    IReadOnlyList<OrderHistoryResponse> History);

internal static class Money
{
    public static string Text(decimal amount) => amount.ToString("F2", CultureInfo.InvariantCulture);
}
