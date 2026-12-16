namespace ShopCart.Dashboard.Features.ListAbandonedCarts;

internal sealed record ListAbandonedCartsQuery(int Page, int Size, DateTimeOffset Now);
