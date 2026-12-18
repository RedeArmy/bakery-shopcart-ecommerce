using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Identity.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Identity.Features.SignOut;

public sealed record SignOutCommand(string RefreshToken);

/// <summary>Revoca toda la familia del token que tiene el navegador. Repetirlo, o cerrar con un token desconocido, no es un error.</summary>
internal sealed class SignOutHandler(SessionStore store, RefreshTokens refreshTokens, IClock clock) : ICommandHandler<SignOutCommand, bool>
{
    public async Task<Result<bool>> HandleAsync(SignOutCommand command, CancellationToken cancellationToken)
    {
        await store.RevokeFamilyByTokenAsync(refreshTokens.Hash(command.RefreshToken), clock.UtcNow.UtcDateTime, cancellationToken);
        return Result.Success(true);
    }
}

internal static class SignOutEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapPost("/logout", async (
                HttpContext context,
                ICommandHandler<SignOutCommand, bool> handler,
                CancellationToken cancellationToken) =>
            {
                var (presented, failure) = await SessionHttp.ReadPresentedAsync(context, cancellationToken);
                if (failure is not null)
                {
                    return failure;
                }

                // Cerrar sesión sin token no tiene nada que revocar: es idempotente y solo limpia la cookie
                if (presented is not null)
                {
                    await handler.HandleAsync(new SignOutCommand(presented), cancellationToken);
                }

                SessionHttp.ClearCookie(context);
                return Results.NoContent();
            })
            .RequireRateLimit(AuthenticationLimits.Refresh)
            .WithName("logout")
            .WithTags("Authentication")
            .WithSummary("Revoke the refresh token family")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status429TooManyRequests);
}
