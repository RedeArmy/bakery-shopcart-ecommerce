using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using ShopCart.Identity.Domain;
using ShopCart.Identity.Infrastructure;
using ShopCart.PersistenceKernel;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.Idempotency;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Identity.Features.SetUserStatus;

public sealed record SetUserStatusCommand(int Actor, int Id, bool IsActive);

public sealed record UserStatusResponse(int IdUser, bool IsActive);

/// <summary>
/// Desactivar revoca todas las sesiones de la cuenta y sus tokens de acceso, porque un token de refresco vigente permitiría seguir operando con una cuenta
/// que ya no debe poder entrar; reactivar limpia el bloqueo. Repetir el mismo estado no cambia nada ni anota nada.
/// </summary>
internal sealed class SetUserStatusHandler(AccountAdministrationDbContext database, IClock clock)
    : ICommandHandler<SetUserStatusCommand, UserStatusResponse>
{
    private static readonly AuditSubject Subject = new("Users", "User");

    public Task<Result<UserStatusResponse>> HandleAsync(SetUserStatusCommand command, CancellationToken cancellationToken) =>
        database.RunAsAdministratorAsync(command.Actor, AccountStatusRules.NotAdministrator, async token =>
        {
            var id = command.Id;

            // Bloquea la fila hasta el final de la transacción: dos cambios de la misma cuenta no se pisan
            var current = await database.Database
                .SqlQuery<bool>($"SELECT CAST(IsActive AS BIT) AS Value FROM dbo.Users WITH (UPDLOCK, ROWLOCK) WHERE IDUser = {id}")
                .ToListAsync(token);
            if (current.Count == 0)
            {
                return Result.Failure<UserStatusResponse>(AccountStatusRules.NotFound);
            }

            if (command.Actor == id && !command.IsActive)
            {
                return Result.Failure<UserStatusResponse>(AccountStatusRules.OwnAccount);
            }

            if (current[0] != command.IsActive)
            {
                if (command.IsActive)
                {
                    await database.Database.ExecuteSqlAsync(
                        $"UPDATE dbo.Users SET IsActive = 1, FailedAttempts = 0, LockedUntil = NULL WHERE IDUser = {id}", token);
                }
                else
                {
                    await database.Database.ExecuteSqlAsync($"UPDATE dbo.Users SET IsActive = 0, TokenVersion = TokenVersion + 1 WHERE IDUser = {id}", token);
                    var now = clock.UtcNow.UtcDateTime;
                    await database.Database.ExecuteSqlAsync(
                        $"UPDATE dbo.RefreshTokens SET RevokedAt = {now} WHERE IDUser = {id} AND RevokedAt IS NULL", token);
                }

                database.Record(command.Actor, Subject, id, "StatusChange", new { IsActive = current[0] }, new { command.IsActive });
            }

            return Result.Success(new UserStatusResponse(id, command.IsActive));
        }, cancellationToken);
}

internal static class SetUserStatusEndpoint
{
    public static void Map(RouteGroupBuilder group, RateLimitPolicy write) =>
        group.MapPatch("/users/{id}", async (
                HttpContext context,
                string id,
                ICommandHandler<SetUserStatusCommand, UserStatusResponse> handler,
                CancellationToken cancellationToken) =>
            {
                if (WriteRequests.ReadId(context, id, out var user) is { } invalid)
                {
                    return invalid;
                }

                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var isActive = body.RequiredFlag("isActive");
                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                var result = await handler.HandleAsync(new SetUserStatusCommand(context.ActorId(), user, isActive), cancellationToken);
                if (result.IsSuccess)
                {
                    return Results.Ok(result.Value);
                }

                var status = result.Error.Code == "NOT_FOUND" ? StatusCodes.Status404NotFound : StatusCodes.Status422UnprocessableEntity;
                return ApiResults.Failure(context, status, result.Error.Code, result.Error.Message);
            })
            .RequireRoles(AccessRoles.Administrator)
            .RequireRateLimit(write)
            .RequireIdempotency(required: true)
            .WithName("adminSetUserStatus")
            .WithTags("Users")
            .WithSummary("Activate or deactivate an account")
            .Produces<UserStatusResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
