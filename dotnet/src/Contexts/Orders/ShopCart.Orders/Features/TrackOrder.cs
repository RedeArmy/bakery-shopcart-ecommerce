using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using ShopCart.Orders.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Orders.Features;

public sealed record TrackOrderQuery(string OrderNumber, string Email);

internal sealed class TrackOrderHandler(OrdersDbContext database) : IQueryHandler<TrackOrderQuery, OrderTrackingResponse?>
{
    public async Task<OrderTrackingResponse?> HandleAsync(TrackOrderQuery query, CancellationToken cancellationToken)
    {
        var number = query.OrderNumber.ToUpperInvariant();
        var email = query.Email;

        // Otro correo responde igual que un número que no existe
        var found = await (
            from order in database.Orders
            join buyer in database.Users on order.UserId equals buyer.Id
            join status in database.Statuses on order.StatusId equals status.Id
            where order.OrderNumber == number && buyer.Email == email
            select new { Order = order, StatusName = status.Name })
            .FirstOrDefaultAsync(cancellationToken);
        if (found is null)
        {
            return null;
        }

        var head = found.Order;
        return new OrderTrackingResponse(
            head.OrderNumber,
            found.StatusName,
            await database.PaymentStatusAsync(head.Id, cancellationToken),
            ApiDates.Instant(head.CreatedAt),
            ApiDates.Day(head.RequestedDeliveryDate),
            head.FulfilmentType,
            head.PickupBranchName,
            await database.HistoryAsync(head.Id, withDetail: false, cancellationToken));
    }
}

internal static class TrackOrderEndpoint
{
    private const int MaxNumberLength = 20;
    private const int MinEmailLength = 3;
    private const int MaxEmailLength = 254;

    public static void Map(RouteGroupBuilder group, RateLimitPolicy limit) =>
        group.MapGet("/orders/track", async (
                HttpContext context,
                IQueryHandler<TrackOrderQuery, OrderTrackingResponse?> handler,
                CancellationToken cancellationToken) =>
            {
                var number = context.Request.Query["orderNumber"].ToString().Trim();
                var email = context.Request.Query["email"].ToString().Trim();
                var issues = new List<ValidationIssue>();
                if (number.Length is 0 or > MaxNumberLength)
                {
                    issues.Add(new ValidationIssue("orderNumber", $"orderNumber must have between 1 and {MaxNumberLength} characters"));
                }

                if (email.Length is < MinEmailLength or > MaxEmailLength)
                {
                    issues.Add(new ValidationIssue("email", $"email must have between {MinEmailLength} and {MaxEmailLength} characters"));
                }

                if (issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, issues);
                }

                var found = await handler.HandleAsync(new TrackOrderQuery(number, email), cancellationToken);
                return found is null ? ApiResults.NotFound(context, "Order not found.") : Results.Ok(found);
            })
            .RequireRateLimit(limit)
            .WithName("trackOrder")
            .WithTags("Orders")
            .WithSummary("Public status of an order")
            .Produces<OrderTrackingResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound);
}
