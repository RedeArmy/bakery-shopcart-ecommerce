using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Identity.Domain;
using ShopCart.Identity.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;

namespace ShopCart.Identity.Features.SetGuestContact;

public sealed record SetGuestContactCommand(int UserId, string Email, string FullName, string? Phone);

/// <summary>Guarda el nombre, el correo y el teléfono del invitado; la base rechaza los correos de cuentas registradas.</summary>
internal sealed class SetGuestContactHandler(SessionStore sessions, GuestStore guests)
    : ICommandHandler<SetGuestContactCommand, UserProfileResponse>
{
    public async Task<Result<UserProfileResponse>> HandleAsync(SetGuestContactCommand command, CancellationToken cancellationToken)
    {
        var account = await sessions.FindProfileAsync(command.UserId, cancellationToken);
        if (account is null)
        {
            return Result.Failure<UserProfileResponse>(GuestRules.AccountNotFound);
        }

        if (!account.IsGuest)
        {
            return Result.Failure<UserProfileResponse>(GuestRules.NotAGuest);
        }

        if (!await guests.SetContactAsync(command.UserId, command.Email, command.FullName, command.Phone, cancellationToken))
        {
            return Result.Failure<UserProfileResponse>(GuestRules.EmailBelongsToAccount);
        }

        var saved = await sessions.FindProfileAsync(command.UserId, cancellationToken);
        return saved is null
            ? Result.Failure<UserProfileResponse>(GuestRules.AccountNotFound)
            : Result.Success(SessionIssuer.Profile(saved));
    }
}

internal static class SetGuestContactEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapPut("/guest/contact", async (
                HttpContext context,
                ICommandHandler<SetGuestContactCommand, UserProfileResponse> handler,
                CancellationToken cancellationToken) =>
            {
                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var email = AccountFormats.ReadEmail(body);
                var fullName = body.RequiredText("fullName", 120);
                var phone = AccountFormats.ReadPhone(body);
                // Un correo inventado como el de la cuenta recién creada no es un dato de contacto
                if (email.EndsWith("@" + GuestRules.PlaceholderDomain, StringComparison.Ordinal))
                {
                    body.Fail("email", "A real contact email is required.");
                }

                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                var result = await handler.HandleAsync(new SetGuestContactCommand(context.ActorId(), email, fullName, phone), cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : SessionHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Customer, AccessRoles.Operator, AccessRoles.Administrator)
            .WithName("setGuestContact")
            .WithTags("Authentication")
            .WithSummary("Save the contact data of the guest")
            .Produces<UserProfileResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status401Unauthorized)
            .Produces<ApiErrorBody>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
