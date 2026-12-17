using System.Text.Json;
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

namespace ShopCart.Catalogue.Features.UpdateVariant;

/// <summary>El SKU, el estado y los atributos de una variante; el precio va aparte. Sin atributos, se quedan como están.</summary>
public sealed record UpdateVariantCommand(
    int Actor,
    int Id,
    string Sku,
    bool IsActive,
    IReadOnlyList<VariantAttributeValue>? Attributes);

internal sealed class UpdateVariantHandler(CatalogueDbContext database, VariantWriter writer)
    : ICommandHandler<UpdateVariantCommand, VariantIdResponse>
{
    public Task<Result<VariantIdResponse>> HandleAsync(UpdateVariantCommand command, CancellationToken cancellationToken) =>
        writer.RunAsync(command.Actor, token => UpdateAsync(command, token), cancellationToken);

    private async Task<Result<VariantIdResponse>> UpdateAsync(UpdateVariantCommand command, CancellationToken token)
    {
        var row = await writer.LockAsync(command.Id, token);
        if (row is null)
        {
            return Result.Failure<VariantIdResponse>(VariantRules.NotFound);
        }

        // Reactivar una variante de un producto retirado la haría comprable sin que el producto aparezca en el catálogo
        if (command.IsActive && !await database.Products.AnyAsync(product => product.Id == row.ProductId && product.IsActive, token))
        {
            return Result.Failure<VariantIdResponse>(VariantRules.CannotActivate);
        }

        if (await writer.SkuInUseAsync(command.Sku, row.Id, token))
        {
            return Result.Failure<VariantIdResponse>(VariantRules.SkuInUse);
        }

        if (command.Attributes is { } requested && VariantRules.RepeatsAName(requested))
        {
            return Result.Failure<VariantIdResponse>(VariantRules.RepeatedAttribute);
        }

        var previous = await SnapshotAsync(row, token);
        row.Sku = command.Sku;
        row.IsActive = command.IsActive;
        if (!await writer.TrySaveAsync(token))
        {
            return Result.Failure<VariantIdResponse>(VariantRules.SkuInUse);
        }

        if (command.Attributes is { } attributes)
        {
            await writer.ReplaceAttributesAsync(row.Id, attributes, token);
        }

        var current = await SnapshotAsync(row, token);
        if (JsonSerializer.Serialize(previous) != JsonSerializer.Serialize(current))
        {
            writer.Record(command.Actor, VariantWriter.Variant, row.Id, "Update", previous, current);
        }

        return Result.Success(new VariantIdResponse(row.Id));
    }

    private async Task<Dictionary<string, object>> SnapshotAsync(VariantRow row, CancellationToken token)
    {
        var values = new Dictionary<string, object> { ["IDVariant"] = row.Id, ["SKU"] = row.Sku, ["IsActive"] = row.IsActive };
        if (await writer.AttributesOfAsync(row.Id, token) is { } attributes)
        {
            values["Attributes"] = attributes;
        }

        return values;
    }
}

internal static class UpdateVariantEndpoint
{
    public static void Map(RouteGroupBuilder group, RateLimitPolicy write) =>
        group.MapPut("/variants/{id}", async (
                HttpContext context,
                string id,
                ICommandHandler<UpdateVariantCommand, VariantIdResponse> handler,
                CancellationToken cancellationToken) =>
            {
                if (WriteRequests.ReadId(context, id, out var variant) is { } invalid)
                {
                    return invalid;
                }

                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var sku = body.RequiredText("sku", 40);
                var isActive = body.RequiredFlag("isActive");
                var attributes = CatalogueHttp.ReadAttributes(body);
                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                var command = new UpdateVariantCommand(context.ActorId(), variant, sku, isActive, attributes);
                var result = await handler.HandleAsync(command, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : CatalogueHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Administrator)
            .RequireRateLimit(write)
            .RequireIdempotency(required: false)
            .WithName("adminUpdateVariant")
            .WithTags("Catalogue")
            .WithSummary("Edit a variant")
            .Produces<VariantIdResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
