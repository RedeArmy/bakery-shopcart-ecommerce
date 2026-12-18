using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Identity.Domain;
using ShopCart.Identity.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Identity.Features.RefreshSession;

public sealed record RefreshSessionCommand(string RefreshToken);

/// <summary>
/// Rota el token de refresco: el anterior deja de servir. Reusar uno ya rotado revoca toda su familia, y eso se confirma aunque la
/// respuesta sea un fallo (por eso la transacción no se deshace con un resultado negativo).
/// </summary>
internal sealed class RefreshSessionHandler(SessionStore store, RefreshTokens refreshTokens, SessionIssuer sessions, IClock clock)
    : ICommandHandler<RefreshSessionCommand, SessionResponse>
{
    public async Task<Result<SessionResponse>> HandleAsync(RefreshSessionCommand command, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow.UtcDateTime;
        var next = refreshTokens.Issue(now);
        var (outcome, userId) = await store.InTransactionAsync(
            token => store.RotateAsync(refreshTokens.Hash(command.RefreshToken), next, now, token),
            cancellationToken);
        if (outcome == RotateOutcome.ReuseDetected)
        {
            return Result.Failure<SessionResponse>(SignInRules.RefreshReused);
        }

        if (outcome != RotateOutcome.Rotated)
        {
            return Result.Failure<SessionResponse>(SignInRules.RefreshInvalid);
        }

        var profile = await store.FindProfileAsync(userId, cancellationToken);
        return profile is { IsActive: true }
            ? Result.Success(sessions.Build(profile, next.Token))
            : Result.Failure<SessionResponse>(SignInRules.RefreshInvalid);
    }
}

internal static class RefreshSessionEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapPost("/refresh", async (
                HttpContext context,
                ICommandHandler<RefreshSessionCommand, SessionResponse> handler,
                CancellationToken cancellationToken) =>
            {
                var (presented, failure) = await SessionHttp.ReadPresentedAsync(context, cancellationToken);
                if (failure is not null)
                {
                    return failure;
                }

                if (presented is null)
                {
                    return ApiResults.ValidationFailed(context, [new ValidationIssue("refreshToken", "Expected string")]);
                }

                var result = await handler.HandleAsync(new RefreshSessionCommand(presented), cancellationToken);
                if (!result.IsSuccess)
                {
                    // Un token inválido o reutilizado no debe seguir viajando: se borra la cookie junto con la respuesta 401
                    SessionHttp.ClearCookie(context);
                    return SessionHttp.Failed(context, result.Error);
                }

                SessionHttp.SetCookie(context, result.Value.RefreshToken);
                return Results.Ok(result.Value);
            })
            .RequireRateLimit(AuthenticationLimits.Refresh)
            .WithName("refreshSession")
            .WithTags("Authentication")
            .WithSummary("Rotate the refresh token")
            .Produces<SessionResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status401Unauthorized)
            .Produces<ApiErrorBody>(StatusCodes.Status429TooManyRequests);
}
