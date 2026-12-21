using ShopCart.SharedKernel;

namespace ShopCart.Cart.Domain;

/// <summary>De quién es un carrito: de una cuenta o de un visitante que se identifica con el token que eligió su navegador.</summary>
public abstract record CartOwner
{
    private CartOwner()
    {
    }

    public sealed record Account(int UserId) : CartOwner;

    public sealed record Visitor(Guid Token) : CartOwner;
}

/// <summary>Los fallos del carrito. Los de un cupón que no vale los da <c>CouponRules.RejectionOf</c>.</summary>
public static class CartRules
{
    public static readonly DomainError AccountRequired = new("ACCOUNT_REQUIRED", "Coupons are only available with an account.");

    public static readonly DomainError CartNotFound = new("NOT_FOUND", "Cart not found.");

    public static readonly DomainError CartEmpty = new("BUSINESS_RULE_VIOLATION", "The cart is empty.");

    /// <summary>La tasa de IVA cuando la configuración no la trae (o no es un número), como <c>FU_Cart_Totals</c>.</summary>
    public const int DefaultVatRate = 12;
}
