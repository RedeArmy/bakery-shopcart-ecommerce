using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using ShopCart.Identity.Domain;
using ShopCart.Identity.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Identity.Features.RegisterUser;

public sealed record RegisterUserCommand(string Email, string Password, string FullName, string? Phone);

/// <summary>Cuerpo de respuesta del alta (openapi.yaml).</summary>
public sealed record RegisteredUserResponse(int IdUser);

internal sealed class RegisterUserHandler(IdentityDbContext accounts, RegistrationDbContext registrations)
    : ICommandHandler<RegisterUserCommand, RegisteredUserResponse>
{
    public async Task<Result<RegisteredUserResponse>> HandleAsync(RegisterUserCommand command, CancellationToken cancellationToken)
    {
        // Un invitado con este correo no cuenta: puede registrarse quien antes compró sin cuenta
        if (await accounts.Users.AnyAsync(user => user.Email == command.Email && !user.IsGuest, cancellationToken))
        {
            return Result.Failure<RegisteredUserResponse>(RegistrationRules.EmailAlreadyRegistered);
        }

        var row = new RegistrationRow
        {
            RoleId = RegistrationRules.CustomerRole,
            Email = command.Email,
            PasswordHash = await Argon2idPasswordHasher.HashAsync(command.Password),
            FullName = command.FullName,
            Phone = command.Phone,
        };
        registrations.Accounts.Add(row);
        try
        {
            await registrations.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // Dos altas simultáneas con el mismo correo pasan la comprobación anterior; el índice único decide cuál gana
            return Result.Failure<RegisteredUserResponse>(RegistrationRules.EmailAlreadyRegistered);
        }

        return Result.Success(new RegisteredUserResponse(row.Id));
    }
}

internal static partial class RegisterUserEndpoint
{
    // El tope de la puerta de entrada del alta (docs/api/conventions.md): por dirección, que aquí aún no hay cuenta
    private static readonly RateLimitPolicy Limit = new("authentication", 5, TimeSpan.FromMinutes(1));

    // Los mismos formatos que aplicaba Zod en Express
    [GeneratedRegex(@"^(?!\.)(?!.*\.\.)[A-Za-z0-9_'+\-\.]*[A-Za-z0-9_+-]@([A-Za-z0-9][A-Za-z0-9\-]*\.)+[A-Za-z]{2,}\z")]
    private static partial Regex EmailFormat();

    [GeneratedRegex(@"^[0-9+() -]{6,20}\z")]
    private static partial Regex PhoneFormat();

    public static void Map(RouteGroupBuilder group) =>
        group.MapPost("/register", async (
                HttpContext context,
                ICommandHandler<RegisterUserCommand, RegisteredUserResponse> handler,
                CancellationToken cancellationToken) =>
            {
                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var command = Read(body);
                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                var result = await handler.HandleAsync(command, cancellationToken);
                return result.IsSuccess
                    ? Results.Json(result.Value, statusCode: StatusCodes.Status201Created)
                    : ApiResults.Failure(context, StatusCodes.Status409Conflict, result.Error.Code, result.Error.Message);
            })
            .RequireRateLimit(Limit)
            .WithName("register")
            .WithTags("Authentication")
            .WithSummary("Create a customer account")
            .Produces<RegisteredUserResponse>(StatusCodes.Status201Created)
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorBody>(StatusCodes.Status429TooManyRequests);

    private static RegisterUserCommand Read(BodyReader body)
    {
        var email = body.RequiredText("email", 256).ToLowerInvariant();
        if (email.Length > 0 && !EmailFormat().IsMatch(email))
        {
            body.Fail("email", "Invalid email address");
        }

        // Largo mínimo de NIST; el máximo evita que una contraseña enorme se use para agotar el servidor con argon2
        var password = body.RequiredSecret("password", 10, 128);
        var fullName = body.RequiredText("fullName", 120);
        var phone = body.OptionalTrimmed("phone");
        if (phone is not null && !PhoneFormat().IsMatch(phone))
        {
            body.Fail("phone", "phone must have 6 to 20 digits, spaces or + ( ) -");
        }

        return new RegisterUserCommand(email, password, fullName, phone);
    }
}
