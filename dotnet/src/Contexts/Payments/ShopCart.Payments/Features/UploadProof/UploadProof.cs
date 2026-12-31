using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Payments.Domain;
using ShopCart.Payments.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.FileUploads;
using ShopCart.WebKernel.Idempotency;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Payments.Features.UploadProof;

public sealed record UploadProofCommand(
    int UserId, int Order, byte[] Content, string FileName, string ReferenceNumber, DateOnly DepositDate, decimal DepositedAmount, int? BankAccountId);

public sealed record ProofStoredResponse(int IdPaymentProof, int IdPayment);

/// <summary>
/// El archivo se valida por sus bytes, se guarda con un nombre opaco fuera de la base de datos y se registra. Si la base de datos lo
/// rechaza, se borra. Si falla de otra forma no se sabe si llegó a registrarse: se deja, y la limpieza de huérfanos decide después.
/// </summary>
internal sealed class UploadProofHandler(DepositWriter writer, IProofStore proofs, IClock clock)
    : ICommandHandler<UploadProofCommand, ProofStoredResponse>
{
    public async Task<Result<ProofStoredResponse>> HandleAsync(UploadProofCommand command, CancellationToken cancellationToken)
    {
        if (ProofRules.MimeTypeOf(command.Content) is not { } mimeType)
        {
            return Result.Failure<ProofStoredResponse>(ProofRules.UnsupportedType);
        }

        var open = await writer.OpenDepositAsync(command.UserId, command.Order, cancellationToken);
        if (!open.IsSuccess)
        {
            return Result.Failure<ProofStoredResponse>(open.Error);
        }

        if (command.DepositedAmount <= 0)
        {
            return Result.Failure<ProofStoredResponse>(ProofRules.InvalidAmount);
        }

        var now = clock.UtcNow.UtcDateTime;
        now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMillisecond));
        var key = await proofs.SaveAsync(command.Content, cancellationToken);
        var registered = await writer.RegisterAsync(
            new NewProof(
                command.UserId, open.Value, ProofRules.SafeFileName(command.FileName), key, mimeType, command.Content.Length,
                Convert.ToHexStringLower(SHA256.HashData(command.Content)), command.ReferenceNumber, command.DepositDate, command.DepositedAmount,
                command.BankAccountId),
            now,
            cancellationToken);
        if (!registered.IsSuccess)
        {
            // Aunque quien subió ya se haya ido: el rechazo está decidido
            await proofs.RemoveAsync(key, CancellationToken.None);
            return Result.Failure<ProofStoredResponse>(registered.Error);
        }

        return Result.Success(new ProofStoredResponse(registered.Value, open.Value));
    }
}

internal static partial class UploadProofEndpoint
{
    private const string Field = "file";

    /// <summary>Cinco comprobantes por minuto y cuenta: cada uno escribe en disco.</summary>
    private static readonly RateLimitPolicy Limit = new("proof-upload", 5, TimeSpan.FromMinutes(1), PerAccount: true, Shared: true);

    // Importe de la API: texto decimal con exactamente dos decimales (ADR-0020)
    [GeneratedRegex(@"^\d{1,16}\.\d{2}$", RegexOptions.ECMAScript)]
    private static partial Regex Money();

    public static void Map(RouteGroupBuilder group) =>
        group.MapPost("/orders/{id}/payment/proofs", async (
                HttpContext context,
                string id,
                ICommandHandler<UploadProofCommand, ProofStoredResponse> handler,
                CancellationToken cancellationToken) =>
            {
                var form = context.Request.HasFormContentType ? await context.Request.ReadFormAsync(cancellationToken) : FormCollection.Empty;
                var reference = form["referenceNumber"].ToString().Trim();
                var day = form["depositDate"].ToString();
                var amount = form["depositedAmount"].ToString();
                var account = form["idBankAccount"].ToString();

                List<ValidationIssue> issues = [];
                if (reference.Length is 0 or > 40)
                {
                    issues.Add(new ValidationIssue("referenceNumber", "referenceNumber must have 1 to 40 characters"));
                }

                if (!DateOnly.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var deposited))
                {
                    issues.Add(new ValidationIssue("depositDate", "depositDate must be a date"));
                }

                if (!Money().IsMatch(amount))
                {
                    issues.Add(new ValidationIssue("depositedAmount", "Amounts are decimal strings such as \"145.00\""));
                }

                int? bankAccount = null;
                if (account.Length > 0)
                {
                    if (int.TryParse(account, NumberStyles.None, CultureInfo.InvariantCulture, out var chosen) && chosen > 0)
                    {
                        bankAccount = chosen;
                    }
                    else
                    {
                        issues.Add(new ValidationIssue("idBankAccount", "idBankAccount must be a positive integer"));
                    }
                }

                if (WriteRequests.ReadId(context, id, out var order) is { } failure)
                {
                    return failure;
                }

                if (issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, issues);
                }

                if (form.Files.GetFile(Field) is not { } file)
                {
                    return ApiResults.Failure(context, StatusCodes.Status400BadRequest, "VALIDATION_ERROR", "The file field is required");
                }

                // Del tamaño exacto: un MemoryStream crece a saltos y ToArray lo copia otra vez. El filtro de subida ya acotó la longitud
                var content = new byte[file.Length];
                await using (var stream = file.OpenReadStream())
                {
                    await stream.ReadExactlyAsync(content, cancellationToken);
                }

                var result = await handler.HandleAsync(
                    new UploadProofCommand(
                        context.ActorId(), order, content, file.FileName, reference, deposited,
                        decimal.Parse(amount, CultureInfo.InvariantCulture), bankAccount),
                    cancellationToken);
                return result.IsSuccess
                    ? Results.Json(result.Value, statusCode: StatusCodes.Status201Created)
                    : DepositHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Customer)
            .RequireRateLimit(Limit)
            // Antes que la idempotencia: la huella se calcula con el formulario ya leído dentro de sus límites
            .RequireSingleFileUpload(Field, "PAYMENT_PROOF_MAX_BYTES", ProofMaxBytes)
            .RequireIdempotency(required: true)
            .WithName("uploadProof")
            .WithTags("Payments")
            .WithSummary("Upload the deposit proof")
            .Produces<ProofStoredResponse>(StatusCodes.Status201Created)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorBody>(StatusCodes.Status413PayloadTooLarge)
            .Produces<ApiErrorBody>(StatusCodes.Status415UnsupportedMediaType)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);

    // El mismo tope que la restricción de la columna (CK_PaymentProofs_SizeBytes)
    private const int ProofMaxBytes = 5 * 1024 * 1024;
}
