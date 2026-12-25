using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using ShopCart.Payments.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel.Authentication;

namespace ShopCart.Payments.Features.ListBankAccounts;

public sealed record ListBankAccountsQuery;

/// <summary>Todas las cuentas, también las desactivadas. La del cliente, con solo las activas, es otra consulta.</summary>
internal sealed class ListBankAccountsHandler(PaymentsDbContext database)
    : IQueryHandler<ListBankAccountsQuery, IReadOnlyList<BankAccountResponse>>
{
    public async Task<IReadOnlyList<BankAccountResponse>> HandleAsync(ListBankAccountsQuery query, CancellationToken cancellationToken) =>
        await database.BankAccounts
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

internal static class ListBankAccountsEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapGet("/", async (IQueryHandler<ListBankAccountsQuery, IReadOnlyList<BankAccountResponse>> handler, CancellationToken cancellationToken) =>
                Results.Ok(await handler.HandleAsync(new ListBankAccountsQuery(), cancellationToken)))
            .RequireRoles(AccessRoles.Administrator)
            .WithName("adminListBankAccounts")
            .WithTags("Payments")
            .WithSummary("Bank accounts, including inactive ones")
            .Produces<IReadOnlyList<BankAccountResponse>>();
}
