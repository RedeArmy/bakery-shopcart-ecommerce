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

namespace ShopCart.Catalogue.Features.DeactivateCategory;

public sealed record DeactivateCategoryCommand(int Actor, int Id);

/// <summary>"Eliminar" es desactivar. Repetirlo no es un error ni deja otra entrada en la bitácora.</summary>
internal sealed class DeactivateCategoryHandler(CatalogueDbContext database, CategoryWriter writer)
    : ICommandHandler<DeactivateCategoryCommand, CategoryStateResponse>
{
    public Task<Result<CategoryStateResponse>> HandleAsync(DeactivateCategoryCommand command, CancellationToken cancellationToken) =>
        writer.RunAsync(command.Actor, async token =>
        {
            var row = await writer.LockAsync(command.Id, token);
            if (row is null)
            {
                return Result.Failure<CategoryStateResponse>(CategoryRules.NotFound);
            }

            if (row.IsActive)
            {
                // Desactivarla con contenido lo dejaría colgando de una categoría que el catálogo ya no muestra
                if (await database.Products.AnyAsync(product => product.CategoryId == row.Id && product.IsActive, token)
                    || await database.Categories.AnyAsync(category => category.ParentId == row.Id && category.IsActive, token))
                {
                    return Result.Failure<CategoryStateResponse>(CategoryRules.StillInUse);
                }

                row.IsActive = false;
                writer.Record(command.Actor, row.Id, "Deactivate", new { IsActive = true }, new { IsActive = false });
            }

            return Result.Success(new CategoryStateResponse(row.Id, false));
        }, cancellationToken);
}

internal static class DeactivateCategoryEndpoint
{
    public static void Map(RouteGroupBuilder group, RateLimitPolicy write) =>
        group.MapDelete("/categories/{id}", async (
                HttpContext context,
                string id,
                ICommandHandler<DeactivateCategoryCommand, CategoryStateResponse> handler,
                CancellationToken cancellationToken) =>
            {
                if (WriteRequests.ReadId(context, id, out var category) is { } invalid)
                {
                    return invalid;
                }

                var result = await handler.HandleAsync(new DeactivateCategoryCommand(context.ActorId(), category), cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : CatalogueHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Administrator)
            .RequireRateLimit(write)
            .RequireIdempotency(required: false)
            .WithName("adminDeactivateCategory")
            .WithTags("Catalogue")
            .WithSummary("Deactivate a category")
            .Produces<CategoryStateResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
