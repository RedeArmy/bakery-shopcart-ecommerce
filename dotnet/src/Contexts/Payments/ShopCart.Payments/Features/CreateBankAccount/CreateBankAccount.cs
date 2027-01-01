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

namespace ShopCart.Payments.Features.CreateBankAccount;

public sealed record CreateBankAccountCommand(int Actor, BankAccountDetails Details);

internal sealed class CreateBankAccountHandler(PaymentsDbContext database, BankAccountWriter writer)
    : ICommandHandler<CreateBankAccountCommand, BankAccountIdResponse>
{
    public Task<Result<BankAccountIdResponse>> HandleAsync(CreateBankAccountCommand command, CancellationToken cancellationToken) =>
        writer.RunAsync(command.Actor, async token =>
        {
            var details = command.Details;
            if (!BankAccountRules.Banks.Contains(details.BankName))
            {
                return Result.Failure<BankAccountIdResponse>(BankAccountRules.UnknownBank);
            }

            var row = new BankAccountRow
            {
                BankName = details.BankName,
                AccountType = details.AccountType,
                AccountNumber = details.AccountNumber,
                HolderName = details.HolderName,
                Instructions = details.Instructions,
                IsActive = details.IsActive,
            };
            database.BankAccounts.Add(row);
            if (!await writer.TrySaveAsync(token))
            {
                return Result.Failure<BankAccountIdResponse>(await writer.RepeatedAsync(details, row.Id, token));
            }

            await writer.RecordAsync(command.Actor, "Create", row, token);
            return Result.Success(new BankAccountIdResponse(row.Id));
        }, cancellationToken);
}

internal static class CreateBankAccountEndpoint
{
    public static void Map(RouteGroupBuilder group, RateLimitPolicy write) =>
        group.MapPost("/", async (
                HttpContext context,
                ICommandHandler<CreateBankAccountCommand, BankAccountIdResponse> handler,
                CancellationToken cancellationToken) =>
            {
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

                var result = await handler.HandleAsync(new CreateBankAccountCommand(context.ActorId(), details), cancellationToken);
                return result.IsSuccess
                    ? Results.Json(result.Value, statusCode: StatusCodes.Status201Created)
                    : BankAccountHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Administrator)
            .RequireRateLimit(write)
            .RequireIdempotency(required: true)
            .WithName("adminCreateBankAccount")
            .WithTags("Payments")
            .WithSummary("Add a bank account")
            .Produces<BankAccountIdResponse>(StatusCodes.Status201Created)
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
