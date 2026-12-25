using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using ShopCart.Payments.Features.ListBankAccounts;
using ShopCart.Payments.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel.Authentication;

namespace ShopCart.Payments.Features.ListActiveBankAccounts;

public sealed record ListActiveBankAccountsQuery;

/// <summary>Las cuentas donde depositar, para quien paga: solo las activas, y se ven sin elegir ninguna.</summary>
internal sealed class ListActiveBankAccountsHandler(PaymentReadsDbContext database)
    : IQueryHandler<ListActiveBankAccountsQuery, IReadOnlyList<BankAccountResponse>>
{
    public async Task<IReadOnlyList<BankAccountResponse>> HandleAsync(ListActiveBankAccountsQuery query, CancellationToken cancellationToken) =>
        await database.BankAccounts
            .Where(account => account.IsActive)
            .OrderBy(account => account.BankName)
            .ThenBy(account => account.Id)
            .Select(account => new BankAccountResponse(
                account.Id,
                account.BankName,
                account.AccountType,
                account.AccountNumber,
                account.HolderName,
                account.Currency,
                account.Instructions,
                account.IsActive))
            .ToListAsync(cancellationToken);
}

internal static class ListActiveBankAccountsEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapGet("/bank-accounts", async (
                IQueryHandler<ListActiveBankAccountsQuery, IReadOnlyList<BankAccountResponse>> handler,
                CancellationToken cancellationToken) =>
                Results.Ok(await handler.HandleAsync(new ListActiveBankAccountsQuery(), cancellationToken)))
            .RequireRoles(AccessRoles.Customer)
            .WithName("listBankAccounts")
            .WithTags("Payments")
            .WithSummary("The active bank accounts, as information for whoever pays by deposit")
            .Produces<IReadOnlyList<BankAccountResponse>>();
}
