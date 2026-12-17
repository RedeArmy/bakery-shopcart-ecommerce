using System.Globalization;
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

namespace ShopCart.Catalogue.Features.ChangeVariantPrice;

public sealed record ChangeVariantPriceCommand(int Actor, int Id, decimal Price);

/// <summary>
/// Cambia el precio y deja el anterior en la bitácora. Los pedidos ya creados guardan su propio precio. Repetir el mismo no deja
/// entrada.
/// </summary>
internal sealed class ChangeVariantPriceHandler(VariantWriter writer) : ICommandHandler<ChangeVariantPriceCommand, int>
{
    public async Task<Result<int>> HandleAsync(ChangeVariantPriceCommand command, CancellationToken cancellationToken)
    {
        if (command.Price <= 0)
        {
            return Result.Failure<int>(VariantRules.PriceNotPositive);
        }

        return await writer.RunAsync(command.Actor, async token =>
        {
            var row = await writer.LockAsync(command.Id, token);
            if (row is null)
            {
                return Result.Failure<int>(VariantRules.NotFound);
            }

            if (row.Price != command.Price)
            {
                var previous = new { Price = Text(row.Price) };
                row.Price = command.Price;
                writer.Record(command.Actor, VariantWriter.Price, row.Id, "Update", previous, new { Price = Text(row.Price) });
            }

            return Result.Success(row.Id);
        }, cancellationToken);
    }

    // El precio se registra como texto con dos decimales, igual que viaja por la API (ADR-0020)
    private static string Text(decimal price) => price.ToString("F2", CultureInfo.InvariantCulture);
}

internal static class ChangeVariantPriceEndpoint
{
    public static void Map(RouteGroupBuilder group, RateLimitPolicy write) =>
        group.MapPatch("/variants/{id}/price", async (
                HttpContext context,
                string id,
                ICommandHandler<ChangeVariantPriceCommand, int> handler,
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

                var price = body.RequiredMoney("price");
                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                var command = new ChangeVariantPriceCommand(context.ActorId(), variant, decimal.Parse(price, CultureInfo.InvariantCulture));
                var result = await handler.HandleAsync(command, cancellationToken);
                // Se devuelve el importe como llegó, como hacía Express
                return result.IsSuccess
                    ? Results.Ok(new VariantPriceResponse(result.Value, price))
                    : CatalogueHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Administrator)
            .RequireRateLimit(write)
            .RequireIdempotency(required: true)
            .WithName("adminChangeVariantPrice")
            .WithTags("Catalogue")
            .WithSummary("Change the price of a variant")
            .Produces<VariantPriceResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
