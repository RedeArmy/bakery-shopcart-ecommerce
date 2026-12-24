using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http;
using ShopCart.Cart.Domain;
using ShopCart.Cart.Infrastructure;
using ShopCart.Pricing.Domain;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;

namespace ShopCart.Cart.Features;

/// <summary>Una línea del carrito tal como la ve el cliente (openapi.yaml, <c>CartLine</c>).</summary>
public sealed record CartLineResponse(
    int IdCartItem,
    int IdVariant,
    string Sku,
    string ProductName,
    int Quantity,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Inscription,
    string UnitPrice,
    string LineTotal,
    int Available,
    bool IsAvailable);

/// <summary>El carrito con sus importes ya valorados (openapi.yaml, <c>Cart</c>).</summary>
public sealed record CartResponse(
    int? IdCart,
    string? CouponCode,
    string? CouponReason,
    string Subtotal,
    string Discount,
    string Total,
    string Vat,
    string TaxableBase,
    int ItemCount,
    bool HasUnavailableLines,
    IReadOnlyList<CartLineResponse> Lines);

/// <summary>Lo que comparten los endpoints del carrito: cómo se valora, quién es el dueño y cómo se responde un fallo.</summary>
internal static class CartView
{
    public const string TokenHeader = "X-Cart-Token";

    // El estado de cada rechazo de cupón sale de las reglas de precios; los demás fallos del carrito son 404 o 422
    private static readonly Dictionary<string, int> StatusOfCouponRejection = Enum.GetValues<CouponReason>()
        .Select(CouponRules.RejectionOf)
        .OfType<CouponRejection>()
        .ToDictionary(rejection => rejection.Code, rejection => rejection.Status);

    public static CartResponse Empty { get; } = new(null, null, null, "0.00", "0.00", "0.00", "0.00", "0.00", 0, false, []);

    public static string Text(long cents) => Money.FromCents(cents).ToString();

    public static IReadOnlyList<PricedLine> Priced(LoadedCart cart) =>
        [.. cart.Lines.Select(line => new PricedLine(
            line.Id,
            (long)(line.Price * 100),
            line.Quantity,
            cart.Coupon?.CategoryId is null || cart.CoveredCategories.Contains(line.CategoryId)))];

    /// <summary>Una línea que ya no se puede comprar tal como está: retirada, o sin las unidades que pide.</summary>
    public static bool IsUnavailable(LineRow line) => !line.IsActive || line.FreeUnits < line.Quantity * line.UnitsPerPack;

    /// <summary>Valora el carrito con las reglas de <c>ShopCart.Pricing</c>: los importes son de C#, no de la base.</summary>
    public static CartResponse Build(LoadedCart cart, DateTime now)
    {
        if (cart.Header is null)
        {
            return Empty;
        }

        var lines = Priced(cart);
        var terms = CartReader.TermsOf(cart.Coupon);
        var vatInRange = cart.VatRate is >= 0 and <= 100;
        var totals = CartPricing.Price(lines, terms, cart.CustomerUses, vatInRange ? cart.VatRate : 0, now);
        // Una tasa fuera de 0 a 100 no se puede aplicar: el IVA y la base se muestran en cero, como hacía la función de la base
        var vat = vatInRange ? totals.VatCents : 0;
        var taxableBase = vatInRange ? totals.BaseCents : 0;

        return new CartResponse(
            cart.Header.Id,
            cart.Coupon?.Code,
            totals.CouponReason?.ToString(),
            Text(totals.SubtotalCents),
            Text(totals.DiscountCents),
            Text(totals.TotalCents),
            Text(vat),
            Text(taxableBase),
            cart.Lines.Sum(line => line.Quantity),
            cart.Lines.Any(IsUnavailable),
            [.. cart.Lines.Select(line => new CartLineResponse(
                line.Id,
                line.VariantId,
                line.Sku,
                line.ProductName,
                line.Quantity,
                line.Inscription,
                Text((long)(line.Price * 100)),
                Text((long)(line.Price * 100) * line.Quantity),
                line.FreeUnits / line.UnitsPerPack,
                line.IsActive))]);
    }

    /// <summary>El dueño del carrito: la cuenta del token si lo hay; si no, el token del visitante. Sin ninguno, <c>null</c>.</summary>
    public static (CartOwner? Owner, IResult? Failure) OwnerOf(HttpContext context)
    {
        if (context.User.Identity?.IsAuthenticated == true)
        {
            return (new CartOwner.Account(context.ActorId()), null);
        }

        var header = context.Request.Headers[TokenHeader].ToString();
        if (header.Length == 0)
        {
            return (null, null);
        }

        return Guid.TryParseExact(header, "D", out var token)
            ? (new CartOwner.Visitor(token), null)
            : (null, ApiResults.Failure(context, StatusCodes.Status400BadRequest, "CART_TOKEN_INVALID", "The X-Cart-Token header must be a UUID"));
    }

    public static IResult TokenRequired(HttpContext context) =>
        ApiResults.Failure(context, StatusCodes.Status400BadRequest, "CART_TOKEN_REQUIRED", "Send a bearer token or an X-Cart-Token header");

    public static IResult Failed(HttpContext context, DomainError error) =>
        ApiResults.Failure(context, StatusOf(error.Code), error.Code, error.Message);

    private static int StatusOf(string code)
    {
        if (StatusOfCouponRejection.TryGetValue(code, out var status))
        {
            return status;
        }

        return code switch
        {
            "VALIDATION_ERROR" => StatusCodes.Status400BadRequest,
            "NOT_FOUND" => StatusCodes.Status404NotFound,
            "INSUFFICIENT_STOCK" or "CONFLICT" or "CART_HAS_UNAVAILABLE_LINES" or "RESERVATION_EXPIRED" or "IDEMPOTENCY_KEY_IN_USE"
                => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status422UnprocessableEntity,
        };
    }
}
