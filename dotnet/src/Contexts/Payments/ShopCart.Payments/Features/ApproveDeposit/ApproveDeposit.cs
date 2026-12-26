using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Payments.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;

namespace ShopCart.Payments.Features.ApproveDeposit;

public sealed record ApproveDepositCommand(int Actor, int Payment);

/// <summary>Un depósito en revisión se aprueba solo si el monto depositado es exactamente el del pedido.</summary>
internal sealed class ApproveDepositHandler(ReviewWriter writer, IClock clock) : ICommandHandler<ApproveDepositCommand, ReviewOutcomeResponse>
{
    public async Task<Result<ReviewOutcomeResponse>> HandleAsync(ApproveDepositCommand command, CancellationToken cancellationToken) =>
        ReviewHttp.Wrap(await writer.ApproveDepositAsync(command.Actor, command.Payment, ReviewHttp.Now(clock), cancellationToken));
}

internal static class ApproveDepositEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapPost("/admin/payments/{id}/approve", async (
                HttpContext context,
                string id,
                ICommandHandler<ApproveDepositCommand, ReviewOutcomeResponse> handler,
                CancellationToken cancellationToken) =>
            WriteRequests.ReadId(context, id, out var payment) is { } failure
                ? failure
                : ReviewHttp.Answer(context, await handler.HandleAsync(new ApproveDepositCommand(context.ActorId(), payment), cancellationToken)))
            .AsReview("adminApproveDeposit", "Approve a deposit under review");
}
