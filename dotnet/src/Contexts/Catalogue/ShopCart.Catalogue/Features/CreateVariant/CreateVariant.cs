using System.Globalization;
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

namespace ShopCart.Catalogue.Features.CreateVariant;

/// <summary>El alta de una variante con su precio inicial. Nace sin existencias: solo entran por el libro de inventario.</summary>
public sealed record CreateVariantCommand(
    int Actor,
    int ProductId,
    string Sku,
    decimal Price,
    IReadOnlyList<VariantAttributeValue>? Attributes,
    int UnitsPerPack,
    int? StockVariantId);

internal sealed class CreateVariantHandler(CatalogueDbContext database, VariantWriter writer)
    : ICommandHandler<CreateVariantCommand, VariantIdResponse>
{
    public async Task<Result<VariantIdResponse>> HandleAsync(CreateVariantCommand command, CancellationToken cancellationToken)
    {
        if (command.Price <= 0)
        {
            return Result.Failure<VariantIdResponse>(VariantRules.PriceNotPositive);
        }

        return await writer.RunAsync(command.Actor, token => CreateAsync(command, token), cancellationToken);
    }

    private async Task<Result<VariantIdResponse>> CreateAsync(CreateVariantCommand command, CancellationToken token)
    {
        var product = await database.Products
            .Where(row => row.Id == command.ProductId)
            .Select(row => new { row.IsActive })
            .SingleOrDefaultAsync(token);
        if (product is null)
        {
            return Result.Failure<VariantIdResponse>(VariantRules.ProductNotFound);
        }

        if (!product.IsActive)
        {
            return Result.Failure<VariantIdResponse>(VariantRules.InactiveProduct);
        }

        if (await writer.SkuInUseAsync(command.Sku, null, token))
        {
            return Result.Failure<VariantIdResponse>(VariantRules.SkuInUse);
        }

        // La existencia compartida la guarda una variante del mismo producto que guarde la suya, no una que la tome de otra
        if (command.StockVariantId is { } holder && !await database.Variants.AnyAsync(
                variant => variant.Id == holder && variant.ProductId == command.ProductId && variant.StockVariantId == null, token))
        {
            return Result.Failure<VariantIdResponse>(VariantRules.WrongStockVariant);
        }

        var row = new VariantRow
        {
            ProductId = command.ProductId,
            Sku = command.Sku,
            Price = command.Price,
            UnitsPerPack = command.UnitsPerPack,
            StockVariantId = command.StockVariantId,
            IsActive = true,
        };
        database.Variants.Add(row);
        if (!await writer.TrySaveAsync(token))
        {
            return Result.Failure<VariantIdResponse>(VariantRules.SkuInUse);
        }

        if (command.Attributes is { } attributes)
        {
            if (VariantRules.RepeatsAName(attributes))
            {
                return Result.Failure<VariantIdResponse>(VariantRules.RepeatedAttribute);
            }

            await writer.ReplaceAttributesAsync(row.Id, attributes, token);
        }

        writer.Record(command.Actor, VariantWriter.Variant, row.Id, "Create", null, Snapshot(row));
        return Result.Success(new VariantIdResponse(row.Id));
    }

    // FOR JSON omitía las columnas nulas: la variante que guarda su existencia no lleva IDStockVariant
    private static Dictionary<string, object> Snapshot(VariantRow row)
    {
        var values = new Dictionary<string, object>
        {
            ["IDVariant"] = row.Id,
            ["IDProduct"] = row.ProductId,
            ["SKU"] = row.Sku,
            ["Price"] = row.Price.ToString("F2", CultureInfo.InvariantCulture),
            ["UnitsPerPack"] = row.UnitsPerPack,
        };
        if (row.StockVariantId is { } holder)
        {
            values["IDStockVariant"] = holder;
        }

        values["IsActive"] = row.IsActive;
        return values;
    }
}

internal static class CreateVariantEndpoint
{
    public static void Map(RouteGroupBuilder group, RateLimitPolicy write) =>
        group.MapPost("/variants", async (
                HttpContext context,
                ICommandHandler<CreateVariantCommand, VariantIdResponse> handler,
                CancellationToken cancellationToken) =>
            {
                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var product = body.RequiredId("productId");
                var sku = body.RequiredText("sku", 40);
                var price = body.RequiredMoney("price");
                var attributes = CatalogueHttp.ReadAttributes(body);
                var units = body.Whole("unitsPerPack", 1, 1000, 1);
                var stockVariant = body.OptionalId("stockVariantId");
                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                var command = new CreateVariantCommand(
                    context.ActorId(), product, sku, decimal.Parse(price, CultureInfo.InvariantCulture), attributes, units, stockVariant);
                var result = await handler.HandleAsync(command, cancellationToken);
                return result.IsSuccess
                    ? Results.Json(result.Value, statusCode: StatusCodes.Status201Created)
                    : CatalogueHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Administrator)
            .RequireRateLimit(write)
            .RequireIdempotency(required: true)
            .WithName("adminCreateVariant")
            .WithTags("Catalogue")
            .WithSummary("Create a variant")
            .Produces<VariantIdResponse>(StatusCodes.Status201Created)
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
