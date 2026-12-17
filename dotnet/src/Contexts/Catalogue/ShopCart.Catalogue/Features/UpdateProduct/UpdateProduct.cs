using System.Text.RegularExpressions;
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

namespace ShopCart.Catalogue.Features.UpdateProduct;

/// <summary>Con <c>RowVersion</c>, la edición se rechaza si el producto cambió desde que se leyó (concurrencia optimista).</summary>
public sealed record UpdateProductCommand(int Actor, int Id, ProductDetails Details, byte[]? RowVersion);

internal sealed class UpdateProductHandler(CatalogueDbContext database, ProductWriter writer)
    : ICommandHandler<UpdateProductCommand, ProductIdResponse>
{
    public Task<Result<ProductIdResponse>> HandleAsync(UpdateProductCommand command, CancellationToken cancellationToken) =>
        writer.RunAsync(command.Actor, async token =>
        {
            var row = await writer.LockAsync(command.Id, token);
            if (row is null)
            {
                return Result.Failure<ProductIdResponse>(ProductRules.NotFound);
            }

            if (command.RowVersion is { } read && !read.AsSpan().SequenceEqual(row.RowVersion))
            {
                return Result.Failure<ProductIdResponse>(ProductRules.ModifiedBySomeoneElse);
            }

            var details = command.Details;
            if (!await writer.CategoryIsActiveAsync(details.CategoryId, token))
            {
                return Result.Failure<ProductIdResponse>(ProductRules.CategoryNotFound);
            }

            var previous = ProductWriter.Snapshot(row);
            row.CategoryId = details.CategoryId;
            row.Name = details.Name;
            row.Description = details.Description;
            row.LeadTimeDays = details.LeadTimeDays;
            // Guardar renueva la versión de la fila aunque nada cambie, como hacía el procedimiento
            database.Entry(row).Property(product => product.Name).IsModified = true;
            var current = ProductWriter.Snapshot(row);
            if (!previous.Equals(current))
            {
                writer.Record(command.Actor, row.Id, "Update", previous, current);
            }

            return Result.Success(new ProductIdResponse(row.Id));
        }, cancellationToken);
}

internal static partial class UpdateProductEndpoint
{
    // Los 8 bytes de un ROWVERSION en base64
    [GeneratedRegex("^[A-Za-z0-9+/]{11}=$")]
    private static partial Regex RowVersionFormat();

    public static void Map(RouteGroupBuilder group, RateLimitPolicy write) =>
        group.MapPut("/products/{id}", async (
                HttpContext context,
                string id,
                ICommandHandler<UpdateProductCommand, ProductIdResponse> handler,
                CancellationToken cancellationToken) =>
            {
                if (WriteRequests.ReadId(context, id, out var product) is { } invalid)
                {
                    return invalid;
                }

                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var details = CatalogueHttp.ReadProduct(body);
                var rowVersion = body.OptionalText("rowVersion", 12);
                if (rowVersion is not null && !RowVersionFormat().IsMatch(rowVersion))
                {
                    body.Fail("rowVersion", "rowVersion must be the version that was read");
                }

                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                var command = new UpdateProductCommand(context.ActorId(), product, details, rowVersion is null ? null : Convert.FromBase64String(rowVersion));
                var result = await handler.HandleAsync(command, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : CatalogueHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Administrator)
            .RequireRateLimit(write)
            .RequireIdempotency(required: false)
            .WithName("adminUpdateProduct")
            .WithTags("Catalogue")
            .WithSummary("Edit a product")
            .Produces<ProductIdResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
