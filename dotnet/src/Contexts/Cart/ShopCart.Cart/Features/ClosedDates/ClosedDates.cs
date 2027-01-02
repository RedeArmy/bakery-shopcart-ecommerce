using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using ShopCart.Cart.Domain;
using ShopCart.Cart.Infrastructure;
using ShopCart.PersistenceKernel;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.Idempotency;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Cart.Features.ClosedDates;

/// <summary>Una fecha en que no se entrega, con los pedidos que ya estaban hechos para ese día.</summary>
public sealed record ClosedDateResponse(string Date, string? Reason, int Orders);

public sealed record ClosedDatesResponse(IReadOnlyList<ClosedDateResponse> Dates);

public sealed record ListClosedDatesQuery;

public sealed record CloseDateCommand(int Actor, DateOnly Date, string? Reason);

public sealed record ReopenDateCommand(int Actor, DateOnly Date);

internal sealed record ClosedDateRow(DateOnly ClosedDate, string? Reason, int Orders);

internal static class ClosedDateRules
{
    public static readonly DomainError NotAdministrator = new("FORBIDDEN", "Only an administrator can change the closed dates");

    public static readonly AuditSubject Subject = new("Settings", "ClosedDate");

    // De hoy en adelante: las fechas pasadas ya no deciden nada. Estado 6 de la semilla: pedido cancelado
    public static async Task<ClosedDatesResponse> ReadAsync(CartDbContext database, DateOnly today, CancellationToken cancellationToken) =>
        new([.. (await database.Database.SqlQuery<ClosedDateRow>($"""
            SELECT c.ClosedDate, c.Reason,
                   (SELECT COUNT(*) FROM dbo.Orders AS o WHERE o.RequestedDeliveryDate = c.ClosedDate AND o.IDOrderStatus <> 6) AS Orders
            FROM dbo.ClosedDates AS c
            WHERE c.ClosedDate >= {today}
            ORDER BY c.ClosedDate
            """).ToListAsync(cancellationToken)).Select(row => new ClosedDateResponse(ApiDates.Day(row.ClosedDate), row.Reason, row.Orders))]);
}

internal sealed class ListClosedDatesHandler(CartDbContext database, IClock clock)
    : IQueryHandler<ListClosedDatesQuery, ClosedDatesResponse>
{
    public Task<ClosedDatesResponse> HandleAsync(ListClosedDatesQuery query, CancellationToken cancellationToken) =>
        ClosedDateRules.ReadAsync(database, DeliveryWindow.LocalDay(clock.UtcNow.UtcDateTime), cancellationToken);
}

internal sealed class CloseDateHandler(CartDbContext database, IClock clock) : ICommandHandler<CloseDateCommand, ClosedDatesResponse>
{
    public Task<Result<ClosedDatesResponse>> HandleAsync(CloseDateCommand command, CancellationToken cancellationToken) =>
        database.RunAsAdministratorAsync(command.Actor, ClosedDateRules.NotAdministrator, async token =>
        {
            var changed = await database.Database.ExecuteSqlAsync($"""
                UPDATE dbo.ClosedDates SET Reason = {command.Reason} WHERE ClosedDate = {command.Date};
                IF @@ROWCOUNT = 0 INSERT INTO dbo.ClosedDates (ClosedDate, Reason) VALUES ({command.Date}, {command.Reason});
                """, token);
            if (changed > 0)
            {
                // Una fecha no es una clave numérica: la bitácora usa 0 y dice cuál
                database.Record(command.Actor, ClosedDateRules.Subject, 0, "Create", null,
                    new { Date = ApiDates.Day(command.Date), command.Reason });
            }

            return Result.Success(await ClosedDateRules.ReadAsync(database, DeliveryWindow.LocalDay(clock.UtcNow.UtcDateTime), token));
        }, cancellationToken);
}

internal sealed class ReopenDateHandler(CartDbContext database, IClock clock) : ICommandHandler<ReopenDateCommand, ClosedDatesResponse>
{
    public Task<Result<ClosedDatesResponse>> HandleAsync(ReopenDateCommand command, CancellationToken cancellationToken) =>
        database.RunAsAdministratorAsync(command.Actor, ClosedDateRules.NotAdministrator, async token =>
        {
            if (await database.Database.ExecuteSqlAsync($"DELETE FROM dbo.ClosedDates WHERE ClosedDate = {command.Date}", token) > 0)
            {
                database.Record(command.Actor, ClosedDateRules.Subject, 0, "Deactivate", new { Date = ApiDates.Day(command.Date) }, new { Closed = false });
            }

            return Result.Success(await ClosedDateRules.ReadAsync(database, DeliveryWindow.LocalDay(clock.UtcNow.UtcDateTime), token));
        }, cancellationToken);
}

internal static class ClosedDatesEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/", async (IQueryHandler<ListClosedDatesQuery, ClosedDatesResponse> handler, CancellationToken cancellationToken) =>
                Results.Ok(await handler.HandleAsync(new ListClosedDatesQuery(), cancellationToken)))
            .RequireRoles(AccessRoles.Administrator)
            .WithName("adminListClosedDates")
            .WithTags("Settings")
            .WithSummary("The closed dates from today on")
            .Produces<ClosedDatesResponse>();

        group.MapPut("/{date}", async (
                HttpContext context,
                string date,
                ICommandHandler<CloseDateCommand, ClosedDatesResponse> handler,
                CancellationToken cancellationToken) =>
            {
                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var reason = body.OptionalText("reason", 100);
                if (!TryDay(date, out var day))
                {
                    body.Fail("date", "date must be a day such as 2027-12-25");
                }

                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                return Answer(context, await handler.HandleAsync(new CloseDateCommand(context.ActorId(), day, reason), cancellationToken));
            })
            .RequireRoles(AccessRoles.Administrator)
            .RequireRateLimit(WriteRequests.Policy)
            .RequireIdempotency(required: false)
            .WithName("adminCloseDate")
            .WithTags("Settings")
            .WithSummary("Close a date for deliveries and pickups")
            .Produces<ClosedDatesResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest);

        group.MapDelete("/{date}", async (
                HttpContext context,
                string date,
                ICommandHandler<ReopenDateCommand, ClosedDatesResponse> handler,
                CancellationToken cancellationToken) =>
            {
                if (!TryDay(date, out var day))
                {
                    return ApiResults.ValidationFailed(context, [new ValidationIssue("date", "date must be a day such as 2027-12-25")]);
                }

                return Answer(context, await handler.HandleAsync(new ReopenDateCommand(context.ActorId(), day), cancellationToken));
            })
            .RequireRoles(AccessRoles.Administrator)
            .RequireRateLimit(WriteRequests.Policy)
            .RequireIdempotency(required: false)
            .WithName("adminReopenDate")
            .WithTags("Settings")
            .WithSummary("Take orders again for a closed date")
            .Produces<ClosedDatesResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest);
    }

    private static bool TryDay(string text, out DateOnly day) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out day);

    private static IResult Answer(HttpContext context, Result<ClosedDatesResponse> result) =>
        result.IsSuccess
            ? Results.Ok(result.Value)
            : ApiResults.Failure(context, StatusCodes.Status403Forbidden, result.Error.Code, result.Error.Message);
}
