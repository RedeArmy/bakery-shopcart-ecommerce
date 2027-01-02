using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Cart.Domain;
using ShopCart.Cart.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Cart.Features.GetPaymentMethods;

public sealed record GetPaymentMethodsQuery(int UserId, string Fulfilment, DateOnly? DeliveryDate);

/// <summary>openapi.yaml, <c>MethodOffer</c>. <c>Reason</c> es el código estable de por qué no está disponible.</summary>
public sealed record MethodOfferResponse(
    int IdPaymentMethod,
    string Code,
    string Kind,
    string Title,
    string? Description,
    bool Available,
    string? Reason,
    string? DeadlineAt);

public sealed record OfferedBankAccountResponse(
    int IdBankAccount,
    string BankName,
    string AccountType,
    string AccountNumber,
    string HolderName,
    string Currency,
    string? Instructions,
    bool IsActive);

/// <summary>openapi.yaml, <c>PaymentMethodsView</c>.</summary>
public sealed record PaymentMethodsViewResponse(
    string DeliveryDate,
    string EstimatedDeliveryDate,
    string EarliestDeliveryDate,
    bool DeliveryDateAllowed,
    IReadOnlyList<MethodOfferResponse> Methods,
    IReadOnlyList<OfferedBankAccountResponse> BankAccounts);

internal sealed class GetPaymentMethodsHandler(CartReader carts, CheckoutReader checkout, PaymentKindRules kinds, IClock clock)
    : IQueryHandler<GetPaymentMethodsQuery, PaymentMethodsViewResponse>
{
    public async Task<PaymentMethodsViewResponse> HandleAsync(GetPaymentMethodsQuery query, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow.UtcDateTime;
        now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMillisecond));
        var cart = await carts.FindAsync(new CartOwner.Account(query.UserId), cancellationToken);
        var leadDays = await checkout.LeadDaysAsync(cart?.Id, cancellationToken);
        var settings = await checkout.SettingsAsync(cancellationToken);
        var earliest = DeliveryWindow.LocalDay(now).AddDays(leadDays);
        var calendar = await checkout.CalendarAsync(settings, leadDays, now, cancellationToken);
        var estimated = DeliveryWindow.EstimatedDate(leadDays, now, settings, calendar);
        var latest = DeliveryWindow.LatestDate(leadDays, now, settings);
        var evaluated = query.DeliveryDate ?? estimated;
        var activeAccounts = await checkout.ActiveBankAccountsAsync(cancellationToken);
        var timing = new PaymentTiming(evaluated, leadDays, now, settings, activeAccounts.Count > 0);

        var usesAccounts = false;
        var methods = new List<MethodOfferResponse>();
        foreach (var row in (await checkout.ActiveMethodsAsync(cancellationToken)).Where(row => row.AppliesTo(query.Fulfilment)))
        {
            var rule = kinds.For(row.Kind);
            if (!rule.Offered)
            {
                continue;
            }

            // Una fecha demasiado lejana, cerrada o llena no se puede pedir, se pague como se pague
            var refusal = evaluated > latest ? CheckoutRules.DateTooFar : calendar.Refusal(evaluated);
            var offer = refusal is null ? rule.Offer(timing) : new KindOffer(refusal.Code);
            var expires = offer.Deadline is { } at ? ApiDates.Instant(at) : null;
            methods.Add(new MethodOfferResponse(
                row.Id, row.Code, row.Kind, row.Title, row.Description, offer.Reason is null, offer.Reason, expires));
            usesAccounts |= rule.UsesBankAccount && offer.Reason is null;
        }

        // Las cuentas se muestran como información cuando se puede depositar: no se eligen
        var accounts = usesAccounts ? activeAccounts : [];
        return new PaymentMethodsViewResponse(
            ApiDates.Day(evaluated),
            ApiDates.Day(estimated),
            ApiDates.Day(earliest),
            evaluated >= earliest && evaluated <= latest && calendar.Refusal(evaluated) is null,
            methods,
            [.. accounts.Select(account => new OfferedBankAccountResponse(
                account.Id, account.BankName, account.AccountType, account.AccountNumber, account.HolderName, account.Currency,
                account.Instructions, account.IsActive))]);
    }
}

internal static class GetPaymentMethodsEndpoint
{
    // El mismo límite por dirección que las lecturas del catálogo, como en Express
    private static readonly RateLimitPolicy Limit = new("checkout-methods", 120, TimeSpan.FromMinutes(1));

    private static readonly string[] Fulfilments = ["Delivery", "Pickup"];

    public static void Map(RouteGroupBuilder group) =>
        group.MapGet("/checkout/payment-methods", async (
                HttpContext context,
                IQueryHandler<GetPaymentMethodsQuery, PaymentMethodsViewResponse> handler,
                CancellationToken cancellationToken) =>
            {
                var issues = new List<ValidationIssue>();
                var date = QueryReader.Day(context.Request.Query, "deliveryDate", issues);
                var fulfilment = QueryReader.Choice(context.Request.Query, "fulfilment", Fulfilments, Fulfilments[0], issues);
                if (issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, issues);
                }

                return Results.Ok(await handler.HandleAsync(new GetPaymentMethodsQuery(context.ActorId(), fulfilment, date), cancellationToken));
            })
            .RequireRoles(AccessRoles.Customer)
            .RequireRateLimit(Limit)
            .WithName("getPaymentMethods")
            .WithTags("Checkout")
            .WithSummary("Payment methods offered for the estimated delivery or pickup date")
            .Produces<PaymentMethodsViewResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest);
}
