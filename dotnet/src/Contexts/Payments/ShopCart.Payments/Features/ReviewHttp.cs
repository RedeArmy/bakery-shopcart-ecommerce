using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.Idempotency;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Payments.Features;

public sealed record ReviewOutcomeResponse(string Outcome);

/// <summary>Lo que comparten las tres rutas con las que el personal resuelve un pago.</summary>
internal static class ReviewHttp
{
    private static readonly RateLimitPolicy Limit = new("review", 60, TimeSpan.FromMinutes(1), PerAccount: true);

    public static DateTime Now(IClock clock)
    {
        var now = clock.UtcNow.UtcDateTime;
        return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMillisecond));
    }

    public static IResult Answer(HttpContext context, Result<ReviewOutcomeResponse> result)
    {
        if (result.IsSuccess)
        {
            return Results.Ok(result.Value);
        }

        var status = result.Error.Code == "NOT_FOUND" ? StatusCodes.Status404NotFound : StatusCodes.Status422UnprocessableEntity;
        return ApiResults.Failure(context, status, result.Error.Code, result.Error.Message);
    }

    public static Result<ReviewOutcomeResponse> Wrap(Result<string> outcome) =>
        outcome.IsSuccess
            ? Result.Success(new ReviewOutcomeResponse(outcome.Value))
            : Result.Failure<ReviewOutcomeResponse>(outcome.Error);

    public static RouteHandlerBuilder AsReview(this RouteHandlerBuilder builder, string name, string summary) =>
        builder
            .RequireRoles(AccessRoles.Operator, AccessRoles.Administrator)
            .RequireRateLimit(Limit)
            .RequireIdempotency(required: true)
            .WithName(name)
            .WithTags("Payments")
            .WithSummary(summary)
            .Produces<ReviewOutcomeResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
