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

namespace ShopCart.Branches.Features.CreateBranch;

public sealed record CreateBranchCommand(int Actor, BranchDetails Details);

internal sealed class CreateBranchHandler(BranchesDbContext database, BranchWriter writer)
    : ICommandHandler<CreateBranchCommand, BranchIdResponse>
{
    public Task<Result<BranchIdResponse>> HandleAsync(CreateBranchCommand command, CancellationToken cancellationToken) =>
        writer.RunAsync(command.Actor, async token =>
        {
            var details = command.Details;
            if (await writer.NameInUseAsync(details.Name, null, token))
            {
                return Result.Failure<BranchIdResponse>(BranchRules.NameInUse);
            }

            var row = new BranchRow
            {
                Name = details.Name,
                Line1 = details.Line1,
                Municipality = details.Municipality,
                Department = details.Department,
                Phone = details.Phone,
                OpeningHours = details.OpeningHours,
                IsActive = true,
            };
            database.Branches.Add(row);
            if (!await writer.TrySaveAsync(token))
            {
                return Result.Failure<BranchIdResponse>(BranchRules.NameInUse);
            }

            writer.Record(command.Actor, row.Id, "Create", null, BranchWriter.Snapshot(row));
            return Result.Success(new BranchIdResponse(row.Id));
        }, cancellationToken);
}

internal static class CreateBranchEndpoint
{
    public static void Map(RouteGroupBuilder group, RateLimitPolicy write) =>
        group.MapPost("/", async (
                HttpContext context,
                ICommandHandler<CreateBranchCommand, BranchIdResponse> handler,
                CancellationToken cancellationToken) =>
            {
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

                var result = await handler.HandleAsync(new CreateBranchCommand(context.ActorId(), details), cancellationToken);
                return result.IsSuccess
                    ? Results.Json(result.Value, statusCode: StatusCodes.Status201Created)
                    : BranchHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Administrator)
            .RequireRateLimit(write)
            .RequireIdempotency(required: true)
            .WithName("adminCreateBranch")
            .WithTags("Branches")
            .WithSummary("Add a branch")
            .Produces<BranchIdResponse>(StatusCodes.Status201Created)
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
