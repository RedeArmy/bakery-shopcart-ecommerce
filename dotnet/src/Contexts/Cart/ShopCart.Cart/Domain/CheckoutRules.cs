using ShopCart.SharedKernel;

namespace ShopCart.Cart.Domain;

/// <summary>Por qué un carrito no puede apartar sus unidades, con los códigos y mensajes que daban Express y el procedimiento.</summary>
public static class CheckoutRules
{
    private const string BusinessRule = "BUSINESS_RULE_VIOLATION";

    public static readonly DomainError NothingToBuy = new("CART_EMPTY", "The cart has no items");

    public static readonly DomainError UnavailableLines = new("CART_HAS_UNAVAILABLE_LINES", "A line of the cart can no longer be bought");

    public static readonly DomainError WindowNotConfigured = new(BusinessRule, "The reservation window is not configured.");

    public static readonly DomainError GuestNeedsAccount = new("ACCOUNT_REQUIRED", "Made-to-order products and personalisation need an account.");

    public static readonly DomainError SoldOut = new("CONFLICT", "One or more units are no longer available.");
}
