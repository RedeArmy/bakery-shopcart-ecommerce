using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using ShopCart.Catalogue.Domain;
using ShopCart.Catalogue.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.Idempotency;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Catalogue.Features.DeactivateProduct;

public sealed record DeactivateProductCommand(int Actor, int Id);

/// <summary>Retira el producto junto con todas sus variantes. Repetirlo no es un error ni deja otra entrada en la bitácora.</summary>
internal sealed class DeactivateProductHandler(CatalogueDbContext database, ProductWriter writer)
    : ICommandHandler<DeactivateProductCommand, ProductStateResponse>
{
    public Task<Result<ProductStateResponse>> HandleAsync(DeactivateProductCommand command, CancellationToken cancellationToken) =>
        writer.RunAsync(command.Actor, async token =>
        {
            var row = await writer.LockAsync(command.Id, token);
            if (row is null)
            {
                return Result.Failure<ProductStateResponse>(ProductRules.NotFound);
            }

            if (row.IsActive)
            {
                row.IsActive = false;
                // La reserva de existencias solo mira la variante: desactivarlas impide reservar lo que quede en un carrito
                await database.Variants
                    .Where(variant => variant.ProductId == row.Id && variant.IsActive)
                    .ExecuteUpdateAsync(set => set.SetProperty(variant => variant.IsActive, false), token);
                writer.Record(command.Actor, row.Id, "Deactivate", new { IsActive = true }, new { IsActive = false });
            }

            return Result.Success(new ProductStateResponse(row.Id, false));
        }, cancellationToken);
}

internal static class DeactivateProductEndpoint
{
    public static void Map(RouteGroupBuilder group, RateLimitPolicy write) =>
        group.MapDelete("/products/{id}", async (
                HttpContext context,
                string id,
                ICommandHandler<DeactivateProductCommand, ProductStateResponse> handler,
                CancellationToken cancellationToken) =>
            {
                if (WriteRequests.ReadId(context, id, out var product) is { } invalid)
                {
                    return invalid;
                }

                var result = await handler.HandleAsync(new DeactivateProductCommand(context.ActorId(), product), cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : CatalogueHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Administrator)
            .RequireRateLimit(write)
            .RequireIdempotency(required: false)
            .WithName("adminDeactivateProduct")
            .WithTags("Catalogue")
            .WithSummary("Retire a product and its variants")
            .Produces<ProductStateResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
