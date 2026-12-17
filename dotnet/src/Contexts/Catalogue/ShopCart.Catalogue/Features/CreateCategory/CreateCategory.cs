using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Catalogue.Domain;
using ShopCart.Catalogue.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.Idempotency;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Catalogue.Features.CreateCategory;

public sealed record CreateCategoryCommand(int Actor, CategoryDetails Details);

internal sealed class CreateCategoryHandler(CatalogueDbContext database, CategoryWriter writer)
    : ICommandHandler<CreateCategoryCommand, CategoryIdResponse>
{
    public Task<Result<CategoryIdResponse>> HandleAsync(CreateCategoryCommand command, CancellationToken cancellationToken) =>
        writer.RunAsync(command.Actor, async token =>
        {
            var details = command.Details;
            if (details.ParentId is { } parent && !await writer.ActiveExistsAsync(parent, token))
            {
                return Result.Failure<CategoryIdResponse>(CategoryRules.ParentNotFound);
            }

            if (await writer.NameInUseAsync(details.Name, null, token))
            {
                return Result.Failure<CategoryIdResponse>(CategoryRules.NameInUse);
            }

            var row = new CategoryRow { ParentId = details.ParentId, Name = details.Name, Description = details.Description, IsActive = true };
            database.Categories.Add(row);
            // Se guarda ya para conocer el identificador que anota la bitácora
            if (!await writer.TrySaveAsync(token))
            {
                return Result.Failure<CategoryIdResponse>(CategoryRules.NameInUse);
            }

            writer.Record(command.Actor, row.Id, "Create", null, CategoryWriter.Snapshot(row));
            return Result.Success(new CategoryIdResponse(row.Id));
        }, cancellationToken);
}

internal static class CreateCategoryEndpoint
{
    public static void Map(RouteGroupBuilder group, RateLimitPolicy write) =>
        group.MapPost("/categories", async (
                HttpContext context,
                ICommandHandler<CreateCategoryCommand, CategoryIdResponse> handler,
                CancellationToken cancellationToken) =>
            {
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

                var result = await handler.HandleAsync(new CreateCategoryCommand(context.ActorId(), details), cancellationToken);
                return result.IsSuccess
                    ? Results.Json(result.Value, statusCode: StatusCodes.Status201Created)
                    : CatalogueHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Administrator)
            .RequireRateLimit(write)
            .RequireIdempotency(required: true)
            .WithName("adminCreateCategory")
            .WithTags("Catalogue")
            .WithSummary("Create a category")
            .Produces<CategoryIdResponse>(StatusCodes.Status201Created)
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
