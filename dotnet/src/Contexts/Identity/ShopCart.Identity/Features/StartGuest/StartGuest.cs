using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Identity.Domain;
using ShopCart.Identity.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Identity.Features.StartGuest;

public sealed record StartGuestCommand;

/// <summary>
/// Abre la sesión de quien compra sin registrarse: crea la cuenta de invitado y le da una familia de tokens propia, igual que un inicio
/// de sesión. No hay contraseña ni correo todavía; los datos de contacto llegan después, al pedirlos el pedido.
/// </summary>
internal sealed class StartGuestHandler(GuestStore store, RefreshTokens refreshTokens, SessionIssuer sessions, IClock clock)
    : ICommandHandler<StartGuestCommand, SessionResponse>
{
    public async Task<Result<SessionResponse>> HandleAsync(StartGuestCommand command, CancellationToken cancellationToken)
    {
        var refresh = refreshTokens.Issue(clock.UtcNow.UtcDateTime);
        var (id, email) = await store.CreateWithSessionAsync(refresh, cancellationToken);
        // El perfil se arma con lo que se acaba de guardar: el rol de la vista es siempre el de cliente y el nombre, el provisional
        var profile = new ProfileRow(id, AccessRoles.Customer, email, GuestRules.PlaceholderName, null, IsActive: true, IsGuest: true, TokenVersion: 0);
        return Result.Success(sessions.Build(profile, refresh.Token));
    }
}

internal static class StartGuestEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapPost("/guest", async (
                HttpContext context,
                ICommandHandler<StartGuestCommand, SessionResponse> handler,
                CancellationToken cancellationToken) =>
            {
                var result = await handler.HandleAsync(new StartGuestCommand(), cancellationToken);
                SessionHttp.SetCookie(context, result.Value.RefreshToken);
                return Results.Json(result.Value, statusCode: StatusCodes.Status201Created);
            })
            .RequireRateLimit(AuthenticationLimits.Attempts)
            .WithName("startGuestSession")
            .WithTags("Authentication")
            .WithSummary("Start a guest session")
            .Produces<SessionResponse>(StatusCodes.Status201Created)
            .Produces<ApiErrorBody>(StatusCodes.Status429TooManyRequests);
}
