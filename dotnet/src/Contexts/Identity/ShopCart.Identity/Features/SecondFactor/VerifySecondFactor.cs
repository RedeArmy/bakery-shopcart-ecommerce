using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Identity.Domain;
using ShopCart.Identity.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Identity.Features.SecondFactor;

public sealed record VerifySecondFactorCommand(string ChallengeToken, string Code);

/// <summary>
/// El segundo paso del inicio de sesión de una cuenta que ya tiene el factor: un código de la aplicación de autenticación o uno de
/// recuperación abre la sesión. Un código malo cuenta como intento fallido de la cuenta, así que quien tiene la contraseña no puede probar
/// códigos sin que la cuenta se bloquee.
/// </summary>
internal sealed class VerifySecondFactorHandler(
    SecondFactorAccess access,
    SecondFactorStore factors,
    SessionStore sessions,
    RefreshTokens refreshTokens,
    SessionIssuer issuer,
    IClock clock) : ICommandHandler<VerifySecondFactorCommand, SessionResponse>
{
    public async Task<Result<SessionResponse>> HandleAsync(VerifySecondFactorCommand command, CancellationToken cancellationToken)
    {
        var resolved = await access.ResolveAsync(command.ChallengeToken, cancellationToken);
        if (!resolved.IsSuccess)
        {
            return Result.Failure<SessionResponse>(resolved.Error);
        }

        var account = resolved.Value;
        if (await factors.FindAsync(account.Id, cancellationToken) is not { ConfirmedAt: not null } factor)
        {
            return Result.Failure<SessionResponse>(SecondFactorRules.NotEnrolled);
        }

        if (!await access.AcceptAsync(account, factor, command.Code, cancellationToken))
        {
            return Result.Failure<SessionResponse>(SecondFactorRules.CodeInvalid);
        }

        var now = clock.UtcNow.UtcDateTime;
        var refresh = refreshTokens.Issue(now);
        var opened = await sessions.InTransactionAsync(token => sessions.OpenSessionAsync(account.Id, refresh, now, token), cancellationToken);
        if (!opened)
        {
            return Result.Failure<SessionResponse>(SignInRules.LockedOrDisabled);
        }

        var profile = new ProfileRow(account.Id, account.RoleName, account.Email, account.FullName, account.Phone, account.IsActive, IsGuest: false, account.TokenVersion, account.EmailVerified);
        return Result.Success(issuer.Build(profile, refresh.Token));
    }
}

internal static class VerifySecondFactorEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapPost("/second-factor/verify", async (
                HttpContext context,
                ICommandHandler<VerifySecondFactorCommand, SessionResponse> handler,
                CancellationToken cancellationToken) =>
            {
                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var challenge = body.RequiredSecret("challengeToken", 20, 300);
                var code = body.RequiredSecret("code", 6, 20);
                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                var result = await handler.HandleAsync(new VerifySecondFactorCommand(challenge, code), cancellationToken);
                if (!result.IsSuccess)
                {
                    return SessionHttp.Failed(context, result.Error);
                }

                SessionHttp.SetCookie(context, result.Value.RefreshToken);
                return Results.Ok(result.Value);
            })
            .RequireRateLimit(AuthenticationLimits.Attempts)
            .WithName("verifySecondFactor")
            .WithTags("Authentication")
            .WithSummary("Finish a sign-in with the second factor")
            .Produces<SessionResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status401Unauthorized)
            .Produces<ApiErrorBody>(StatusCodes.Status403Forbidden)
            .Produces<ApiErrorBody>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorBody>(StatusCodes.Status423Locked)
            .Produces<ApiErrorBody>(StatusCodes.Status429TooManyRequests);
}
