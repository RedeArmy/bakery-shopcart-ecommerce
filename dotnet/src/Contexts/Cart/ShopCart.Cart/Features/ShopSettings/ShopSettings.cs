using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using ShopCart.Cart.Infrastructure;
using ShopCart.PersistenceKernel;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.Idempotency;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Cart.Features.ShopSettings;

/// <summary>Lo que el administrador ajusta sin desplegar (TD-47). Los importes viajan como texto con dos decimales (ADR-0020).</summary>
public sealed record ShopSettingsResponse(
    string ShippingCost,
    string FreeShippingFrom,
    int ReservationMinutes,
    int DepositReservationHours,
    int MinDepositHours,
    int RejectionGraceHours,
    int MaxDepositAttempts,
    int MaxDeliveryDaysAhead,
    int MaxOpenCashOrders);

public sealed record GetShopSettingsQuery;

public sealed record UpdateShopSettingsCommand(int Actor, IReadOnlyDictionary<string, string> Values);

/// <summary>Las claves de <c>dbo.Configuration</c> que se pueden cambiar, con sus límites: las mismas que deja ver la vista de V0079.</summary>
internal static class ShopSettingKeys
{
    public static readonly (string Key, string Field, int Minimum, int Maximum)[] Whole =
    [
        ("ReservationMinutes", "reservationMinutes", 5, 120),
        ("DepositReservationHours", "depositReservationHours", 1, 168),
        ("MinDepositHours", "minDepositHours", 1, 72),
        ("RejectionGraceHours", "rejectionGraceHours", 1, 168),
        ("MaxDepositAttempts", "maxDepositAttempts", 1, 10),
        ("MaxDeliveryDaysAhead", "maxDeliveryDaysAhead", 1, 730),
        ("MaxOpenCashOrders", "maxOpenCashOrders", 1, 100),
    ];

    public static readonly (string Key, string Field)[] Money = [("ShippingCost", "shippingCost"), ("FreeShippingFrom", "freeShippingFrom")];

    public const decimal MaxAmount = 10_000m;

    public static readonly DomainError NotAdministrator = new("FORBIDDEN", "Only an administrator can change the shop settings");

    public static ShopSettingsResponse ToResponse(IReadOnlyDictionary<string, string> values)
    {
        string Amount(string key) => values.GetValueOrDefault(key, "0.00");
        int Number(string key) => int.TryParse(values.GetValueOrDefault(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 0;
        return new ShopSettingsResponse(
            Amount("ShippingCost"), Amount("FreeShippingFrom"), Number("ReservationMinutes"), Number("DepositReservationHours"),
            Number("MinDepositHours"), Number("RejectionGraceHours"), Number("MaxDepositAttempts"), Number("MaxDeliveryDaysAhead"),
            Number("MaxOpenCashOrders"));
    }
}

internal sealed class GetShopSettingsHandler(CartDbContext database) : IQueryHandler<GetShopSettingsQuery, ShopSettingsResponse>
{
    public async Task<ShopSettingsResponse> HandleAsync(GetShopSettingsQuery query, CancellationToken cancellationToken) =>
        ShopSettingKeys.ToResponse(await ReadAsync(database, cancellationToken));

    internal static async Task<Dictionary<string, string>> ReadAsync(CartDbContext database, CancellationToken cancellationToken) =>
        (await database.Database.SqlQuery<SettingRow>($"SELECT SettingKey, SettingValue FROM dbo.VW_ShopSettings")
            .ToListAsync(cancellationToken)).ToDictionary(row => row.SettingKey, row => row.SettingValue, StringComparer.Ordinal);
}

internal sealed class UpdateShopSettingsHandler(CartDbContext database) : ICommandHandler<UpdateShopSettingsCommand, ShopSettingsResponse>
{
    private static readonly AuditSubject Subject = new("Settings", "ShopSettings");

    public Task<Result<ShopSettingsResponse>> HandleAsync(UpdateShopSettingsCommand command, CancellationToken cancellationToken) =>
        database.RunAsAdministratorAsync(command.Actor, ShopSettingKeys.NotAdministrator, async token =>
        {
            var current = await GetShopSettingsHandler.ReadAsync(database, token);
            var changed = command.Values.Where(value => current.GetValueOrDefault(value.Key) != value.Value)
                // Siempre en el mismo orden: dos cambios a la vez se esperan en lugar de interbloquearse
                .OrderBy(value => value.Key, StringComparer.Ordinal)
                .ToList();
            foreach (var (key, value) in changed)
            {
                await database.Database.ExecuteSqlAsync($"UPDATE dbo.VW_ShopSettings SET SettingValue = {value} WHERE SettingKey = {key}", token);
            }

            if (changed.Count > 0)
            {
                // La configuración no tiene una clave numérica: la bitácora usa 0 y dice qué cambió
                database.Record(command.Actor, Subject, 0, "Update",
                    changed.ToDictionary(value => value.Key, value => current.GetValueOrDefault(value.Key)),
                    changed.ToDictionary(value => value.Key, value => value.Value));
            }

            return Result.Success(ShopSettingKeys.ToResponse(await GetShopSettingsHandler.ReadAsync(database, token)));
        }, cancellationToken);
}

internal static class ShopSettingsEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/", async (IQueryHandler<GetShopSettingsQuery, ShopSettingsResponse> handler, CancellationToken cancellationToken) =>
                Results.Ok(await handler.HandleAsync(new GetShopSettingsQuery(), cancellationToken)))
            .RequireRoles(AccessRoles.Administrator)
            .WithName("adminGetShopSettings")
            .WithTags("Settings")
            .WithSummary("Read the shipping cost and the payment deadlines")
            .Produces<ShopSettingsResponse>();

        group.MapPut("/", async (
                HttpContext context,
                ICommandHandler<UpdateShopSettingsCommand, ShopSettingsResponse> handler,
                CancellationToken cancellationToken) =>
            {
                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var values = Read(body);
                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                var result = await handler.HandleAsync(new UpdateShopSettingsCommand(context.ActorId(), values), cancellationToken);
                return result.IsSuccess
                    ? Results.Ok(result.Value)
                    : ApiResults.Failure(context, StatusCodes.Status403Forbidden, result.Error.Code, result.Error.Message);
            })
            .RequireRoles(AccessRoles.Administrator)
            .RequireRateLimit(WriteRequests.Policy)
            .RequireIdempotency(required: false)
            .WithName("adminUpdateShopSettings")
            .WithTags("Settings")
            .WithSummary("Change the shipping cost and the payment deadlines")
            .Produces<ShopSettingsResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest);
    }

    private static Dictionary<string, string> Read(BodyReader body)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, field) in ShopSettingKeys.Money)
        {
            var amount = body.RequiredMoney(field);
            if (decimal.Parse(amount, CultureInfo.InvariantCulture) > ShopSettingKeys.MaxAmount)
            {
                body.Fail(field, $"{field} must be at most {ShopSettingKeys.MaxAmount.ToString(CultureInfo.InvariantCulture)}.00");
            }

            values[key] = amount;
        }

        foreach (var (key, field, minimum, maximum) in ShopSettingKeys.Whole)
        {
            values[key] = body.RequiredWhole(field, minimum, maximum).ToString(CultureInfo.InvariantCulture);
        }

        return values;
    }
}
