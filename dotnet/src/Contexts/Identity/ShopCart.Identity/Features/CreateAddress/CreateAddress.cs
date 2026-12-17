using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Identity.Domain;
using ShopCart.Identity.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.Idempotency;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Identity.Features.CreateAddress;

public sealed record CreateAddressCommand(int UserId, AddressDetails Details);

internal sealed class CreateAddressHandler(IdentityDbContext database)
    : ICommandHandler<CreateAddressCommand, AddressIdResponse>
{
    public async Task<Result<AddressIdResponse>> HandleAsync(CreateAddressCommand command, CancellationToken cancellationToken)
    {
        var details = command.Details;
        if (!details.IsActive)
        {
            return Result.Failure<AddressIdResponse>(AddressRules.CreatedInactive);
        }

        var row = new AddressRow
        {
            UserId = command.UserId,
            Label = details.Label,
            Recipient = details.Recipient,
            Phone = details.Phone,
            Line1 = details.Line1,
            Line2 = details.Line2,
            Municipality = details.Municipality,
            Department = details.Department,
            Reference = details.Reference,
            IsActive = true,
        };
        database.Addresses.Add(row);
        await database.SaveChangesAsync(cancellationToken);
        return Result.Success(new AddressIdResponse(row.Id));
    }
}

internal static class CreateAddressEndpoint
{
    public static void Map(RouteGroupBuilder group, RateLimitPolicy write) =>
        group.MapPost("/", async (
                HttpContext context,
                ICommandHandler<CreateAddressCommand, AddressIdResponse> handler,
                CancellationToken cancellationToken) =>
            {
                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var details = AddressHttp.ReadDetails(body);
                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                var result = await handler.HandleAsync(new CreateAddressCommand(context.ActorId(), details), cancellationToken);
                return result.IsSuccess
                    ? Results.Json(result.Value, statusCode: StatusCodes.Status201Created)
                    : AddressHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Customer)
            .RequireRateLimit(write)
            .RequireIdempotency(required: true)
            .WithName("createAddress")
            .WithTags("Addresses")
            .WithSummary("Add an address")
            .Produces<AddressIdResponse>(StatusCodes.Status201Created)
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest);
}
