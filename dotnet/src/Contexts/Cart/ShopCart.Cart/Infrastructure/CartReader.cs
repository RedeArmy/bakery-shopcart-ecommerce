using System.Globalization;
using Microsoft.EntityFrameworkCore;
using ShopCart.Cart.Domain;
using ShopCart.Pricing.Domain;

namespace ShopCart.Cart.Infrastructure;

/// <summary>Lo que se lee de un carrito para mostrarlo y para valorarlo.</summary>
internal sealed record LoadedCart(CartHeader? Header, IReadOnlyList<LineRow> Lines, CouponRow? Coupon, IReadOnlySet<int> CoveredCategories, int CustomerUses, int VatRate);

internal sealed class CartReader(CartDbContext database)
{
    public async Task<CartHeader?> FindAsync(CartOwner owner, CancellationToken cancellationToken)
    {
        var rows = owner switch
        {
            CartOwner.Account account => await database.Database.SqlQuery<CartHeader>($"""
                SELECT TOP (1) IDCart AS Id, IDUser AS UserId, IDCoupon AS CouponId FROM dbo.Carts
                WHERE Status = N'Active' AND IDUser = {account.UserId}
                """).ToListAsync(cancellationToken),
            CartOwner.Visitor visitor => await database.Database.SqlQuery<CartHeader>($"""
                SELECT TOP (1) IDCart AS Id, IDUser AS UserId, IDCoupon AS CouponId FROM dbo.Carts
                WHERE Status = N'Active' AND IDUser IS NULL AND GuestToken = {visitor.Token}
                """).ToListAsync(cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(owner)),
        };
        return rows.SingleOrDefault();
    }

    /// <summary>Lo que hace falta para valorar un carrito. Sin carrito, solo trae la tasa de IVA.</summary>
    public async Task<LoadedCart> LoadAsync(CartHeader? header, CancellationToken cancellationToken)
    {
        var vatRate = await VatRateAsync(cancellationToken);
        if (header is null)
        {
            return new LoadedCart(null, [], null, new HashSet<int>(), 0, vatRate);
        }

        var lines = await database.Database.SqlQuery<LineRow>($"""
            SELECT ci.IDCartItem AS Id, ci.IDVariant AS VariantId, v.SKU AS Sku, p.Name AS ProductName, ci.Quantity, ci.Inscription,
                   v.Price, h.OnHandStock - h.ReservedStock AS FreeUnits, v.UnitsPerPack, CAST(CASE WHEN v.IsActive = 1 AND p.IsActive = 1 THEN 1 ELSE 0 END AS BIT) AS IsActive,
                   p.IDCategory AS CategoryId
            FROM dbo.CartItems AS ci
            JOIN dbo.Variants AS v ON v.IDVariant = ci.IDVariant
            JOIN dbo.Variants AS h ON h.IDVariant = v.IDStockHolder
            JOIN dbo.Products AS p ON p.IDProduct = v.IDProduct
            WHERE ci.IDCart = {header.Id}
            ORDER BY ci.IDCartItem
            """).ToListAsync(cancellationToken);

        CouponRow? coupon = null;
        if (header.CouponId is { } couponId)
        {
            coupon = await CouponByIdAsync(couponId, cancellationToken);
        }

        return await WithCouponAsync(header, lines, coupon, vatRate, cancellationToken);
    }

    public async Task<LoadedCart> WithCouponAsync(CartHeader header, IReadOnlyList<LineRow> lines, CouponRow? coupon, int vatRate, CancellationToken cancellationToken)
    {
        var covered = new HashSet<int>();
        var uses = 0;
        if (coupon?.CategoryId is { } root)
        {
            covered = [.. await database.Database.SqlQuery<int>($"""
                WITH Tree AS (
                  SELECT IDCategory FROM dbo.Categories WHERE IDCategory = {root}
                  UNION ALL
                  SELECT ch.IDCategory FROM dbo.Categories AS ch JOIN Tree AS t ON ch.IDParentCategory = t.IDCategory
                )
                SELECT IDCategory AS Value FROM Tree
                """).ToListAsync(cancellationToken)];
        }

        if (coupon?.PerCustomerUsageLimit is not null && header.UserId is { } userId)
        {
            // Los usos son de la persona, no de la cuenta: cuentan todas las que comparten su correo normalizado
            uses = (await database.Database.SqlQuery<int>($"""
                SELECT COUNT(*) AS Value FROM dbo.CouponUsages AS cu
                WHERE cu.IDCoupon = {coupon.Id} AND cu.IsVoided = 0
                  AND cu.IDUser IN (SELECT u.IDUser FROM dbo.VW_User_EmailKeys AS u WHERE u.EmailKey = (SELECT me.EmailKey FROM dbo.VW_User_EmailKeys AS me WHERE me.IDUser = {userId}))
                """).ToListAsync(cancellationToken)).Single();
        }

        return new LoadedCart(header, lines, coupon, covered, uses, vatRate);
    }

    /// <summary>El cupón de un código, escrito como lo guarda la base (mayúsculas).</summary>
    public async Task<CouponRow?> FindCouponByCodeAsync(string code, CancellationToken cancellationToken) =>
        (await database.Database.SqlQuery<CouponRow>($"""
            SELECT IDCoupon AS Id, Code, Type, Value, MinimumAmount, IsActive, StartsAt, EndsAt, TotalUsageLimit, UsageCount,
                   PerCustomerUsageLimit, IDCategory AS CategoryId FROM dbo.Coupons
            WHERE Code = {code}
            """).ToListAsync(cancellationToken)).SingleOrDefault();

    public async Task<int> VatRateAsync(CancellationToken cancellationToken)
    {
        var values = await database.Database.SqlQuery<string>($"SELECT SettingValue AS Value FROM dbo.Configuration WHERE SettingKey = N'VatRate'")
            .ToListAsync(cancellationToken);
        return values.SingleOrDefault() is { } text && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var rate)
            ? rate
            : CartRules.DefaultVatRate;
    }

    public async Task<bool> IsGuestAccountAsync(int userId, CancellationToken cancellationToken) =>
        (await database.Database.SqlQuery<int>($"SELECT CAST(IsGuest AS INT) AS Value FROM dbo.Users WHERE IDUser = {userId}").ToListAsync(cancellationToken))
        .SingleOrDefault() == 1;

    private async Task<CouponRow?> CouponByIdAsync(int id, CancellationToken cancellationToken) =>
        (await database.Database.SqlQuery<CouponRow>($"""
            SELECT IDCoupon AS Id, Code, Type, Value, MinimumAmount, IsActive, StartsAt, EndsAt, TotalUsageLimit, UsageCount,
                   PerCustomerUsageLimit, IDCategory AS CategoryId FROM dbo.Coupons
            WHERE IDCoupon = {id}
            """).ToListAsync(cancellationToken)).SingleOrDefault();

    public static CouponTerms? TermsOf(CouponRow? coupon) =>
        coupon is null
            ? null
            : new CouponTerms(
                Enum.Parse<CouponType>(coupon.Type),
                (long)(coupon.Value * 100),
                (long)(coupon.MinimumAmount * 100),
                coupon.IsActive,
                coupon.StartsAt,
                coupon.EndsAt,
                coupon.TotalUsageLimit,
                coupon.UsageCount,
                coupon.PerCustomerUsageLimit);
}
