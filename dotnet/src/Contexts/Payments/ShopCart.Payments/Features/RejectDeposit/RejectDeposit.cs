using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Payments.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;

namespace ShopCart.Payments.Features.RejectDeposit;

public sealed record RejectDepositCommand(int Actor, int Payment, string Reason);

/// <summary>Rechazar exige decir por qué: el cliente necesita saber qué corregir.</summary>
internal sealed class RejectDepositHandler(ReviewWriter writer, IClock clock) : ICommandHandler<RejectDepositCommand, ReviewOutcomeResponse>
{
    public async Task<Result<ReviewOutcomeResponse>> HandleAsync(RejectDepositCommand command, CancellationToken cancellationToken) =>
        ReviewHttp.Wrap(await writer.RejectDepositAsync(command.Actor, command.Payment, command.Reason, ReviewHttp.Now(clock), cancellationToken));
}

internal static class RejectDepositEndpoint
{
    private const int MaxReason = 250;

    public static void Map(RouteGroupBuilder group) =>
        group.MapPost("/admin/payments/{id}/reject", async (
                HttpContext context,
                string id,
                ICommandHandler<RejectDepositCommand, ReviewOutcomeResponse> handler,
                CancellationToken cancellationToken) =>
            {
                if (WriteRequests.ReadId(context, id, out var payment) is { } failure)
                {
                    return failure;
                }

                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var reason = body.RequiredText("reason", MaxReason);
                return body.Issues.Count > 0
                    ? ApiResults.ValidationFailed(context, body.Issues)
                    : ReviewHttp.Answer(context, await handler.HandleAsync(new RejectDepositCommand(context.ActorId(), payment, reason), cancellationToken));
            })
            .AsReview("adminRejectDeposit", "Reject a deposit with a reason");
}
