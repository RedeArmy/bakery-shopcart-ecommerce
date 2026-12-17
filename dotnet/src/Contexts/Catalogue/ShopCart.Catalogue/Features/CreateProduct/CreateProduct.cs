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

namespace ShopCart.Catalogue.Features.CreateProduct;

public sealed record CreateProductCommand(int Actor, ProductDetails Details);

internal sealed class CreateProductHandler(CatalogueDbContext database, ProductWriter writer)
    : ICommandHandler<CreateProductCommand, ProductIdResponse>
{
    public Task<Result<ProductIdResponse>> HandleAsync(CreateProductCommand command, CancellationToken cancellationToken) =>
        writer.RunAsync(command.Actor, async token =>
        {
            var details = command.Details;
            if (!await writer.CategoryIsActiveAsync(details.CategoryId, token))
            {
                return Result.Failure<ProductIdResponse>(ProductRules.CategoryNotFound);
            }

            var row = new ProductRow
            {
                CategoryId = details.CategoryId,
                Name = details.Name,
                Description = details.Description,
                LeadTimeDays = details.LeadTimeDays,
                IsActive = true,
            };
            database.Products.Add(row);
            // Se guarda ya para conocer el identificador que anota la bitácora
            await database.SaveChangesAsync(token);
            writer.Record(command.Actor, row.Id, "Create", null, ProductWriter.Snapshot(row));
            return Result.Success(new ProductIdResponse(row.Id));
        }, cancellationToken);
}

internal static class CreateProductEndpoint
{
    public static void Map(RouteGroupBuilder group, RateLimitPolicy write) =>
        group.MapPost("/products", async (
                HttpContext context,
                ICommandHandler<CreateProductCommand, ProductIdResponse> handler,
                CancellationToken cancellationToken) =>
            {
                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var details = CatalogueHttp.ReadProduct(body);
                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                var result = await handler.HandleAsync(new CreateProductCommand(context.ActorId(), details), cancellationToken);
                return result.IsSuccess
                    ? Results.Json(result.Value, statusCode: StatusCodes.Status201Created)
                    : CatalogueHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Administrator)
            .RequireRateLimit(write)
            .RequireIdempotency(required: true)
            .WithName("adminCreateProduct")
            .WithTags("Catalogue")
            .WithSummary("Create a product")
            .Produces<ProductIdResponse>(StatusCodes.Status201Created)
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
