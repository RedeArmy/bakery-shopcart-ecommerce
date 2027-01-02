using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using ShopCart.Identity.Domain;
using ShopCart.Identity.Infrastructure;
using ShopCart.PersistenceKernel;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Identity.Features.RegisterUser;

public sealed record RegisterUserCommand(string Email, string Password, string FullName, string? Phone);

/// <summary>Cuerpo de respuesta del alta (openapi.yaml).</summary>
public sealed record RegisteredUserResponse(int IdUser);

internal sealed class RegisterUserHandler(
    IdentityDbContext accounts, RegistrationDbContext registrations, BreachedPasswords breached, HashingGate hashing)
    : ICommandHandler<RegisterUserCommand, RegisteredUserResponse>
{
    public async Task<Result<RegisteredUserResponse>> HandleAsync(RegisterUserCommand command, CancellationToken cancellationToken)
    {
        // Un invitado con este correo no cuenta: puede registrarse quien antes compró sin cuenta
        if (await accounts.Users.AnyAsync(user => user.Email == command.Email && !user.IsGuest, cancellationToken))
        {
            return Result.Failure<RegisteredUserResponse>(RegistrationRules.EmailAlreadyRegistered);
        }

        if (await breached.ContainsAsync(command.Password, cancellationToken))
        {
            return Result.Failure<RegisteredUserResponse>(RegistrationRules.PasswordBreached);
        }

        var row = new RegistrationRow
        {
            RoleId = RegistrationRules.CustomerRole,
            Email = command.Email,
            PasswordHash = await hashing.RunAsync(() => Argon2idPasswordHasher.HashAsync(command.Password), cancellationToken),
            FullName = command.FullName,
            Phone = command.Phone,
        };
        try
        {
            await CreateAsync(row, cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // Dos altas simultáneas con el mismo correo pasan la comprobación anterior; el índice único decide cuál gana
            return Result.Failure<RegisteredUserResponse>(RegistrationRules.EmailAlreadyRegistered);
        }

        return Result.Success(new RegisteredUserResponse(row.Id));
    }

    // La cuenta y el aviso con el enlace de verificación se confirman juntos
    private Task CreateAsync(RegistrationRow row, CancellationToken cancellationToken) =>
        registrations.Database.CreateExecutionStrategy().ExecuteAsync(async cancel =>
        {
            registrations.ChangeTracker.Clear();
            await using var transaction = await registrations.Database.BeginTransactionAsync(cancel);
            registrations.Accounts.Add(row);
            await registrations.SaveChangesAsync(cancel);
            await registrations.Database.ExecuteSqlAsync(
                $"INSERT INTO dbo.PolicyAcceptances (IDUser, Version) VALUES ({row.Id}, {Policies.Version})", cancel);
            await registrations.EnqueueAsync(OutboxKinds.EmailVerificationRequested, row.Id, cancel);
            await transaction.CommitAsync(cancel);
        }, cancellationToken);
}

internal static class RegisterUserEndpoint
{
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
                var terms = body.OptionalText("termsVersion", 10);
                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                if (terms != Policies.Version)
                {
                    return ApiResults.Failure(context, StatusCodes.Status422UnprocessableEntity, Policies.NotAccepted.Code, Policies.NotAccepted.Message);
                }

                var result = await handler.HandleAsync(command, cancellationToken);
                if (result.IsSuccess)
                {
                    return Results.Json(result.Value, statusCode: StatusCodes.Status201Created);
                }

                var status = result.Error == RegistrationRules.PasswordBreached ? StatusCodes.Status400BadRequest : StatusCodes.Status409Conflict;
                return ApiResults.Failure(context, status, result.Error.Code, result.Error.Message);
            })
            .RequireRateLimit(AuthenticationLimits.Attempts)
            .WithName("register")
            .WithTags("Authentication")
            .WithSummary("Create a customer account")
            .Produces<RegisteredUserResponse>(StatusCodes.Status201Created)
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorBody>(StatusCodes.Status429TooManyRequests);

    private static RegisterUserCommand Read(BodyReader body)
    {
        var email = AccountFormats.ReadEmail(body);

        // Largo mínimo de NIST; el máximo evita que una contraseña enorme se use para agotar el servidor con argon2
        var password = body.RequiredSecret("password", 10, 128);
        var fullName = body.RequiredText("fullName", 120);
        var phone = AccountFormats.ReadPhone(body);
        return new RegisterUserCommand(email, password, fullName, phone);
    }
}
