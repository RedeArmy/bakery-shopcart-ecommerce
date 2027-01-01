using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Payments.Domain;
using ShopCart.Payments.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.Idempotency;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Payments.Features.UpdateBankAccount;

public sealed record UpdateBankAccountCommand(int Actor, int Id, BankAccountDetails Details);

/// <summary>Una cuenta con pagos nunca se borra: se edita o se desactiva.</summary>
internal sealed class UpdateBankAccountHandler(BankAccountWriter writer)
    : ICommandHandler<UpdateBankAccountCommand, BankAccountIdResponse>
{
    public Task<Result<BankAccountIdResponse>> HandleAsync(UpdateBankAccountCommand command, CancellationToken cancellationToken) =>
        writer.RunAsync(command.Actor, async token =>
        {
            var row = await writer.LockAsync(command.Id, token);
            if (row is null)
            {
                return Result.Failure<BankAccountIdResponse>(BankAccountRules.NotFound);
            }

            var details = command.Details;
            // Una cuenta anterior a la lista conserva su nombre: si no, no se podría ni desactivar
            if (details.BankName != row.BankName && !BankAccountRules.Banks.Contains(details.BankName))
            {
                return Result.Failure<BankAccountIdResponse>(BankAccountRules.UnknownBank);
            }

            row.BankName = details.BankName;
            row.AccountType = details.AccountType;
            row.AccountNumber = details.AccountNumber;
            row.HolderName = details.HolderName;
            row.Instructions = details.Instructions;
            row.IsActive = details.IsActive;
            if (!await writer.TrySaveAsync(token))
            {
                return Result.Failure<BankAccountIdResponse>(await writer.RepeatedAsync(details, row.Id, token));
            }

            await writer.RecordAsync(command.Actor, "Update", row, token);
            return Result.Success(new BankAccountIdResponse(row.Id));
        }, cancellationToken);
}

internal static class UpdateBankAccountEndpoint
{
    public static void Map(RouteGroupBuilder group, RateLimitPolicy write) =>
        group.MapPut("/{id}", async (
                HttpContext context,
                string id,
                ICommandHandler<UpdateBankAccountCommand, BankAccountIdResponse> handler,
                CancellationToken cancellationToken) =>
            {
                if (WriteRequests.ReadId(context, id, out var account) is { } invalid)
                {
                    return invalid;
                }

                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var details = BankAccountHttp.ReadDetails(body);
                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                var result = await handler.HandleAsync(new UpdateBankAccountCommand(context.ActorId(), account, details), cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : BankAccountHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Administrator)
            .RequireRateLimit(write)
            .RequireIdempotency(required: false)
            .WithName("adminUpdateBankAccount")
            .WithTags("Payments")
            .WithSummary("Edit a bank account")
            .Produces<BankAccountIdResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status409Conflict);
}
