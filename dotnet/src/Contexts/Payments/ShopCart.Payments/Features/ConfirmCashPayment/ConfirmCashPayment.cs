using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Payments.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;

namespace ShopCart.Payments.Features.ConfirmCashPayment;

public sealed record ConfirmCashPaymentCommand(int Actor, int Payment);

/// <summary>El efectivo se cobra en la sucursal: quien atiende confirma que se recibió y el pedido pasa a pagado.</summary>
internal sealed class ConfirmCashPaymentHandler(ReviewWriter writer, IClock clock) : ICommandHandler<ConfirmCashPaymentCommand, ReviewOutcomeResponse>
{
    public async Task<Result<ReviewOutcomeResponse>> HandleAsync(ConfirmCashPaymentCommand command, CancellationToken cancellationToken) =>
        ReviewHttp.Wrap(await writer.ConfirmCashAsync(command.Actor, command.Payment, ReviewHttp.Now(clock), cancellationToken));
}

internal static class ConfirmCashPaymentEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapPost("/admin/payments/{id}/confirm-cash", async (
                HttpContext context,
                string id,
                ICommandHandler<ConfirmCashPaymentCommand, ReviewOutcomeResponse> handler,
                CancellationToken cancellationToken) =>
            WriteRequests.ReadId(context, id, out var payment) is { } failure
                ? failure
                : ReviewHttp.Answer(context, await handler.HandleAsync(new ConfirmCashPaymentCommand(context.ActorId(), payment), cancellationToken)))
            .AsReview("adminConfirmCashPayment", "Confirm that a cash payment was collected in the branch");
}
