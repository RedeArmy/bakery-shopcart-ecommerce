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

namespace ShopCart.Catalogue.Features.UpdateCategory;

/// <summary>Reemplaza todos los datos de la categoría: un padre que no viene la deja en la raíz.</summary>
public sealed record UpdateCategoryCommand(int Actor, int Id, CategoryDetails Details);

internal sealed class UpdateCategoryHandler(CatalogueDbContext database, CategoryWriter writer)
    : ICommandHandler<UpdateCategoryCommand, CategoryIdResponse>
{
    public Task<Result<CategoryIdResponse>> HandleAsync(UpdateCategoryCommand command, CancellationToken cancellationToken) =>
        writer.RunAsync(command.Actor, async token =>
        {
            var details = command.Details;
            var row = await writer.LockAsync(command.Id, token);
            if (row is null)
            {
                return Result.Failure<CategoryIdResponse>(CategoryRules.NotFound);
            }

            if (details.ParentId is { } parent)
            {
                if (!await writer.ActiveExistsAsync(parent, token))
                {
                    return Result.Failure<CategoryIdResponse>(CategoryRules.ParentNotFound);
                }

                var parents = await database.Categories.ToDictionaryAsync(category => category.Id, category => category.ParentId, token);
                if (CategoryRules.ClosesCycle(row.Id, parent, parents))
                {
                    return Result.Failure<CategoryIdResponse>(CategoryRules.CircularHierarchy);
                }
            }

            if (await writer.NameInUseAsync(details.Name, row.Id, token))
            {
                return Result.Failure<CategoryIdResponse>(CategoryRules.NameInUse);
            }

            var previous = CategoryWriter.Snapshot(row);
            row.Name = details.Name;
            row.Description = details.Description;
            row.ParentId = details.ParentId;
            // Guardar los mismos datos no deja rastro: la bitácora solo registra cambios reales
            var current = CategoryWriter.Snapshot(row);
            if (!previous.Equals(current))
            {
                if (!await writer.TrySaveAsync(token))
                {
                    return Result.Failure<CategoryIdResponse>(CategoryRules.NameInUse);
                }

                writer.Record(command.Actor, row.Id, "Update", previous, current);
            }

            return Result.Success(new CategoryIdResponse(row.Id));
        }, cancellationToken);
}

internal static class UpdateCategoryEndpoint
{
    public static void Map(RouteGroupBuilder group, RateLimitPolicy write) =>
        group.MapPut("/categories/{id}", async (
                HttpContext context,
                string id,
                ICommandHandler<UpdateCategoryCommand, CategoryIdResponse> handler,
                CancellationToken cancellationToken) =>
            {
                if (WriteRequests.ReadId(context, id, out var category) is { } invalid)
                {
                    return invalid;
                }

                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var details = CatalogueHttp.ReadCategory(body);
                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                var result = await handler.HandleAsync(new UpdateCategoryCommand(context.ActorId(), category, details), cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : CatalogueHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Administrator)
            .RequireRateLimit(write)
            .RequireIdempotency(required: false)
            .WithName("adminUpdateCategory")
            .WithTags("Catalogue")
            .WithSummary("Edit a category")
            .Produces<CategoryIdResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
