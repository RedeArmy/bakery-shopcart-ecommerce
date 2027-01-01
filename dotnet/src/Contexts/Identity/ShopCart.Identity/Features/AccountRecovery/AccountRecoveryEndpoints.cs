using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Identity.Domain;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Identity.Features.AccountRecovery;

internal static class AccountRecoveryEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapPost("/password/forgot", async (HttpContext context, AccountRecoveryService service, CancellationToken cancellationToken) =>
            {
                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var email = AccountFormats.ReadEmail(body);
                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                await service.ForgotAsync(email, cancellationToken);
                return Results.Accepted();
            })
            .RequireRateLimit(AuthenticationLimits.Attempts)
            .WithName("forgotPassword")
            .WithTags("Authentication")
            .WithSummary("Send a link to set a new password")
            .Produces(StatusCodes.Status202Accepted)
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status429TooManyRequests);

        group.MapPost("/password/reset", async (HttpContext context, AccountRecoveryService service, CancellationToken cancellationToken) =>
            {
                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var token = body.RequiredSecret("token", 20, 100);
                var password = body.RequiredSecret("password", 10, 128);
                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                var error = await service.ResetAsync(token, password, cancellationToken);
                return error is null ? Results.NoContent() : Refused(context, error);
            })
            .RequireRateLimit(AuthenticationLimits.Attempts)
            .WithName("resetPassword")
            .WithTags("Authentication")
            .WithSummary("Set a new password with the link received by mail")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status429TooManyRequests);

        group.MapPost("/password/change", async (HttpContext context, AccountRecoveryService service, CancellationToken cancellationToken) =>
            {
                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var current = body.RequiredSecret("currentPassword", 1, 128);
                var password = body.RequiredSecret("newPassword", 10, 128);
                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                var result = await service.ChangeAsync(context.ActorId(), current, password, cancellationToken);
                if (!result.IsSuccess)
                {
                    return Refused(context, result.Error);
                }

                SessionHttp.SetCookie(context, result.Value.RefreshToken);
                return Results.Ok(result.Value);
            })
            .RequireRoles(AccessRoles.Customer, AccessRoles.Operator, AccessRoles.Administrator)
            .RequireRateLimit(AuthenticationLimits.Attempts)
            .WithName("changePassword")
            .WithTags("Authentication")
            .WithSummary("Change the own password")
            .Produces<SessionResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status401Unauthorized)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity)
            .Produces<ApiErrorBody>(StatusCodes.Status423Locked)
            .Produces<ApiErrorBody>(StatusCodes.Status429TooManyRequests);

        group.MapPost("/email/verify", async (HttpContext context, AccountRecoveryService service, CancellationToken cancellationToken) =>
            {
                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var token = body.RequiredSecret("token", 20, 100);
                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                var error = await service.VerifyEmailAsync(token, cancellationToken);
                return error is null ? Results.NoContent() : Refused(context, error);
            })
            .RequireRateLimit(AuthenticationLimits.Refresh)
            .WithName("verifyEmail")
            .WithTags("Authentication")
            .WithSummary("Confirm an email address with the link received by mail")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status429TooManyRequests);

        group.MapPost("/email/verification", async (HttpContext context, AccountRecoveryService service, CancellationToken cancellationToken) =>
            {
                await service.ResendVerificationAsync(context.ActorId(), cancellationToken);
                return Results.Accepted();
            })
            .RequireRoles(AccessRoles.Customer, AccessRoles.Operator, AccessRoles.Administrator)
            .RequireRateLimit(AuthenticationLimits.Attempts)
            .WithName("resendEmailVerification")
            .WithTags("Authentication")
            .WithSummary("Send the verification link again")
            .Produces(StatusCodes.Status202Accepted)
            .Produces<ApiErrorBody>(StatusCodes.Status401Unauthorized)
            .Produces<ApiErrorBody>(StatusCodes.Status429TooManyRequests);
    }

    private static IResult Refused(HttpContext context, DomainError error) =>
        error == AccountRecoveryRules.InvalidToken || error == RegistrationRules.PasswordBreached
            ? ApiResults.Failure(context, StatusCodes.Status400BadRequest, error.Code, error.Message)
            : SessionHttp.Failed(context, error);
}
