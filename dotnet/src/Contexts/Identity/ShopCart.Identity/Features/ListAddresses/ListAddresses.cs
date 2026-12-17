using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using ShopCart.Identity.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;

namespace ShopCart.Identity.Features.ListAddresses;

public sealed record ListAddressesQuery(int UserId);

/// <summary>Una dirección tal como la publica el contrato (<c>Address</c> en openapi.yaml).</summary>
public sealed record AddressResponse(
    int IdAddress,
    string Label,
    string Recipient,
    string Phone,
    string Line1,
    string? Line2,
    string Municipality,
    string Department,
    string? Reference,
    bool IsActive);

/// <summary>Las direcciones activas de quien lleva el token: la pertenencia es el propio filtro.</summary>
internal sealed class ListAddressesHandler(IdentityDbContext database)
    : IQueryHandler<ListAddressesQuery, IReadOnlyList<AddressResponse>>
{
    public async Task<IReadOnlyList<AddressResponse>> HandleAsync(ListAddressesQuery query, CancellationToken cancellationToken) =>
        await database.Addresses
            .Where(address => address.UserId == query.UserId && address.IsActive)
            .OrderBy(address => address.Label)
            .ThenBy(address => address.Id)
            .Select(address => new AddressResponse(
                address.Id,
                address.Label,
                address.Recipient,
                address.Phone,
                address.Line1,
                address.Line2,
                address.Municipality,
                address.Department,
                address.Reference,
                address.IsActive))
            .ToListAsync(cancellationToken);
}

internal static class ListAddressesEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapGet("/", async (
                HttpContext context,
                IQueryHandler<ListAddressesQuery, IReadOnlyList<AddressResponse>> handler,
                CancellationToken cancellationToken) =>
                Results.Ok(await handler.HandleAsync(new ListAddressesQuery(context.ActorId()), cancellationToken)))
            .RequireRoles(AccessRoles.Customer)
            .WithName("listAddresses")
            .WithTags("Addresses")
            .WithSummary("Own addresses")
            .Produces<IReadOnlyList<AddressResponse>>();
}
