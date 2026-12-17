using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using ShopCart.Identity.Domain;
using ShopCart.Identity.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.Idempotency;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Identity.Features.UpdateAddress;

public sealed record UpdateAddressCommand(int UserId, int Id, AddressDetails Details);

/// <summary>Con <c>IsActive</c> en falso la dirección se retira sin borrarla. La pertenencia va en la propia búsqueda (anti-IDOR).</summary>
internal sealed class UpdateAddressHandler(IdentityDbContext database)
    : ICommandHandler<UpdateAddressCommand, AddressIdResponse>
{
    public async Task<Result<AddressIdResponse>> HandleAsync(UpdateAddressCommand command, CancellationToken cancellationToken)
    {
        var row = await database.Addresses
            .AsTracking()
            .SingleOrDefaultAsync(address => address.Id == command.Id && address.UserId == command.UserId, cancellationToken);
        if (row is null)
        {
            return Result.Failure<AddressIdResponse>(AddressRules.NotFound);
        }

        var details = command.Details;
        row.Label = details.Label;
        row.Recipient = details.Recipient;
        row.Phone = details.Phone;
        row.Line1 = details.Line1;
        row.Line2 = details.Line2;
        row.Municipality = details.Municipality;
        row.Department = details.Department;
        row.Reference = details.Reference;
        row.IsActive = details.IsActive;
        await database.SaveChangesAsync(cancellationToken);
        return Result.Success(new AddressIdResponse(row.Id));
    }
}

internal static class UpdateAddressEndpoint
{
    public static void Map(RouteGroupBuilder group, RateLimitPolicy write) =>
        group.MapPut("/{id}", async (
                HttpContext context,
                string id,
                ICommandHandler<UpdateAddressCommand, AddressIdResponse> handler,
                CancellationToken cancellationToken) =>
            {
                if (WriteRequests.ReadId(context, id, out var address) is { } invalid)
                {
                    return invalid;
                }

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

                var result = await handler.HandleAsync(new UpdateAddressCommand(context.ActorId(), address, details), cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : AddressHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Customer)
            .RequireRateLimit(write)
            .RequireIdempotency(required: false)
            .WithName("updateAddress")
            .WithTags("Addresses")
            .WithSummary("Edit an own address")
            .Produces<AddressIdResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound);
}
