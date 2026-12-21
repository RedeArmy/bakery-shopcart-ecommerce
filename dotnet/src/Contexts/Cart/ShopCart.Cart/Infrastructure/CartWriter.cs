using Microsoft.EntityFrameworkCore;
using ShopCart.Cart.Domain;
using ShopCart.Cart.Features;
using ShopCart.Pricing.Domain;
using ShopCart.SharedKernel;

namespace ShopCart.Cart.Infrastructure;

/// <summary>Los cambios al carrito de una cuenta. Cada uno es una transacción que bloquea el carrito, como los procedimientos que reemplaza.</summary>
internal sealed class CartWriter(CartDbContext database, CartReader reader)
{
    /// <summary>
    /// Aplica un cupón con las reglas de <c>SP_Cart_ApplyCoupon</c>: una cuenta de invitado no puede, el carrito tiene que existir y no
    /// estar vacío, y el cupón tiene que valer para lo que hay en él (<c>ShopCart.Pricing</c>).
    /// </summary>
    public Task<Result<CartResponse>> ApplyCouponAsync(int userId, string code, DateTime now, CancellationToken cancellationToken) =>
        database.Database.CreateExecutionStrategy().ExecuteAsync(async cancel =>
        {
            await using var transaction = await database.Database.BeginTransactionAsync(cancel);
            if (await reader.IsGuestAccountAsync(userId, cancel))
            {
                return Result.Failure<CartResponse>(CartRules.AccountRequired);
            }

            var locked = await database.Database.SqlQuery<int>($"""
                SELECT IDCart AS Value FROM dbo.Carts WITH (UPDLOCK, ROWLOCK) WHERE IDUser = {userId} AND Status = N'Active'
                """).ToListAsync(cancel);
            if (locked.Count == 0)
            {
                return Result.Failure<CartResponse>(CartRules.CartNotFound);
            }

            var header = await reader.FindAsync(new CartOwner.Account(userId), cancel);
            var current = await reader.LoadAsync(header, cancel);
            if (current.Lines.Count == 0)
            {
                return Result.Failure<CartResponse>(CartRules.CartEmpty);
            }

            var coupon = await reader.FindCouponByCodeAsync(code, cancel);
            var candidate = await reader.WithCouponAsync(header!, current.Lines, coupon, current.VatRate, cancel);
            var terms = CartReader.TermsOf(coupon);
            var eligible = terms is null ? 0 : CartPricing.Allocate(CartView.Priced(candidate), terms).EligibleCents;
            var reason = CouponRules.StatusOf(terms, candidate.CustomerUses, eligible, now);
            if (CouponRules.RejectionOf(reason) is { } rejection)
            {
                return Result.Failure<CartResponse>(new DomainError(rejection.Code, rejection.Message));
            }

            await database.Database.ExecuteSqlAsync($"""
                UPDATE dbo.Carts SET IDCoupon = {coupon!.Id}, LastActivityAt = {now} WHERE IDCart = {header!.Id}
                """, cancel);
            await transaction.CommitAsync(cancel);
            return Result.Success(CartView.Build(candidate, now));
        }, cancellationToken);

    /// <summary>Quita el cupón del carrito activo de la cuenta; si no lleva ninguno, no cambia nada.</summary>
    public async Task RemoveCouponAsync(int userId, DateTime now, CancellationToken cancellationToken) =>
        await database.Database.ExecuteSqlAsync($"""
            UPDATE dbo.Carts SET IDCoupon = NULL, LastActivityAt = {now}
            WHERE IDUser = {userId} AND Status = N'Active' AND IDCoupon IS NOT NULL
            """, cancellationToken);
}
