namespace ShopCart.Dashboard.Features.ListAbandonedCarts;

/// <summary>Un carrito abandonado (<c>AbandonedCart</c> en openapi.yaml). Un visitante aparece sin nombre ni correo.</summary>
public sealed record AbandonedCartResponse(
    int IdCart,
    int? IdUser,
    string? CustomerName,
    string? CustomerEmail,
    int ItemCount,
    string Estimated,
    string LastActivityAt,
    int IdleHours);
