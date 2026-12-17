using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using ShopCart.Payments.Domain;
using ShopCart.Payments.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel.Authentication;

namespace ShopCart.Payments.Features.ListPaymentMethods;

public sealed record ListPaymentMethodsQuery;

/// <summary>Un método de pago de la lista del administrador (<c>PaymentMethod</c> en openapi.yaml).</summary>
public sealed record PaymentMethodResponse(
    int IdPaymentMethod,
    string Code,
    string Kind,
    string Title,
    string? Description,
    bool AppliesToDelivery,
    bool AppliesToPickup,
    bool IsActive);

/// <summary>Los que administra el administrador, con los desactivados. La tarjeta no: depende de las credenciales del proveedor.</summary>
internal sealed class ListPaymentMethodsHandler(PaymentsDbContext database)
    : IQueryHandler<ListPaymentMethodsQuery, IReadOnlyList<PaymentMethodResponse>>
{
    public async Task<IReadOnlyList<PaymentMethodResponse>> HandleAsync(ListPaymentMethodsQuery query, CancellationToken cancellationToken) =>
        await database.PaymentMethods
            .Where(method => method.Kind != PaymentKinds.Card)
            .OrderBy(method => method.Id)
            .Select(method => new PaymentMethodResponse(
                method.Id,
                method.Code,
                method.Kind,
                method.Title ?? method.Name,
                method.Description,
                method.AppliesToDelivery,
                method.AppliesToPickup,
                method.IsActive))
            .ToListAsync(cancellationToken);
}

internal static class ListPaymentMethodsEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapGet("/", async (IQueryHandler<ListPaymentMethodsQuery, IReadOnlyList<PaymentMethodResponse>> handler, CancellationToken cancellationToken) =>
                Results.Ok(await handler.HandleAsync(new ListPaymentMethodsQuery(), cancellationToken)))
            .RequireRoles(AccessRoles.Administrator)
            .WithName("adminListPaymentMethods")
            .WithTags("PaymentMethods")
            .WithSummary("The payment methods an administrator manages, including deactivated ones")
            .Produces<IReadOnlyList<PaymentMethodResponse>>();
}
