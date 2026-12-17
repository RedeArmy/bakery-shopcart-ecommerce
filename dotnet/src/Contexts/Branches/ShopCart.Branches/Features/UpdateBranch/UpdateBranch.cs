using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Branches.Domain;
using ShopCart.Branches.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.Idempotency;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Branches.Features.UpdateBranch;

public sealed record UpdateBranchCommand(int Actor, int Id, BranchDetails Details);

/// <summary>Los pedidos ya hechos conservan la copia de los datos que guardaron.</summary>
internal sealed class UpdateBranchHandler(BranchWriter writer, IClock clock)
    : ICommandHandler<UpdateBranchCommand, BranchIdResponse>
{
    public Task<Result<BranchIdResponse>> HandleAsync(UpdateBranchCommand command, CancellationToken cancellationToken) =>
        writer.RunAsync(command.Actor, async token =>
        {
            var row = await writer.LockAsync(command.Id, token);
            if (row is null)
            {
                return Result.Failure<BranchIdResponse>(BranchRules.NotFound);
            }

            if (!row.IsActive)
            {
                return Result.Failure<BranchIdResponse>(BranchRules.Inactive);
            }

            var details = command.Details;
            if (await writer.NameInUseAsync(details.Name, row.Id, token))
            {
                return Result.Failure<BranchIdResponse>(BranchRules.NameInUse);
            }

            var previous = BranchWriter.Snapshot(row);
            row.Name = details.Name;
            row.Line1 = details.Line1;
            row.Municipality = details.Municipality;
            row.Department = details.Department;
            row.Phone = details.Phone;
            row.OpeningHours = details.OpeningHours;
            row.UpdatedAt = clock.UtcNow.UtcDateTime;
            if (!await writer.TrySaveAsync(token))
            {
                return Result.Failure<BranchIdResponse>(BranchRules.NameInUse);
            }

            writer.Record(command.Actor, row.Id, "Update", previous, BranchWriter.Snapshot(row));
            return Result.Success(new BranchIdResponse(row.Id));
        }, cancellationToken);
}

internal static class UpdateBranchEndpoint
{
    public static void Map(RouteGroupBuilder group, RateLimitPolicy write) =>
        group.MapPut("/{id}", async (
                HttpContext context,
                string id,
                ICommandHandler<UpdateBranchCommand, BranchIdResponse> handler,
                CancellationToken cancellationToken) =>
            {
                if (WriteRequests.ReadId(context, id, out var branch) is { } invalid)
                {
                    return invalid;
                }

                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var details = BranchHttp.ReadDetails(body);
                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                var result = await handler.HandleAsync(new UpdateBranchCommand(context.ActorId(), branch, details), cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : BranchHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Administrator)
            .RequireRateLimit(write)
            .RequireIdempotency(required: false)
            .WithName("adminUpdateBranch")
            .WithTags("Branches")
            .WithSummary("Edit an active branch")
            .Produces<BranchIdResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
