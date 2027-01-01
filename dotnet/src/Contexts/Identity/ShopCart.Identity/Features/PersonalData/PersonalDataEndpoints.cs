using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Identity.Domain;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Identity.Features.PersonalData;

internal static class PersonalDataEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/data", async (HttpContext context, PersonalDataService service, CancellationToken cancellationToken) =>
            {
                var data = await service.ExportAsync(context.ActorId(), cancellationToken);
                if (data is null)
                {
                    return SessionHttp.Failed(context, SignInRules.ProfileNotFound);
                }

                context.Response.Headers.CacheControl = "no-store";
                return Results.Ok(data);
            })
            .RequireRoles(AccessRoles.Customer)
            .RequireRateLimit(AuthenticationLimits.Attempts)
            .WithName("exportPersonalData")
            .WithTags("Account")
            .WithSummary("Copy of the own personal data")
            .Produces<PersonalDataResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound);

        group.MapPost("/erasure", async (HttpContext context, PersonalDataService service, CancellationToken cancellationToken) =>
            {
                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var password = body.RequiredSecret("password", 1, 128);
                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                var error = await service.EraseAsync(context.ActorId(), password, cancellationToken);
                if (error is null)
                {
                    return Results.NoContent();
                }

                return error == PersonalDataService.OpenBusiness
                    ? ApiResults.Failure(context, StatusCodes.Status422UnprocessableEntity, error.Code, error.Message)
                    : SessionHttp.Failed(context, error);
            })
            .RequireRoles(AccessRoles.Customer)
            .RequireRateLimit(AuthenticationLimits.Attempts)
            .WithName("eraseAccount")
            .WithTags("Account")
            .WithSummary("Erase the own account")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
    }
}
