using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using ShopCart.Payments.Domain;
using ShopCart.Payments.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Payments.Features.DownloadProof;

/// <summary>Quien es cliente busca en un pedido suyo; el personal, en un pago.</summary>
public sealed record DownloadProofQuery(int Actor, bool AsStaff, int Owner, int Proof);

public sealed record ProofFileResponse(string StorageKey, string MimeType, string FileName);

/// <summary>Nulo si el comprobante no existe o no es de quien pregunta: las dos cosas responden igual.</summary>
internal sealed class DownloadProofHandler(PaymentReadsDbContext database) : IQueryHandler<DownloadProofQuery, ProofFileResponse?>
{
    public async Task<ProofFileResponse?> HandleAsync(DownloadProofQuery query, CancellationToken cancellationToken)
    {
        var found = await (
            from proof in database.Proofs
            join payment in database.Payments on proof.PaymentId equals payment.Id
            join order in database.Orders on payment.OrderId equals order.Id
            where proof.Id == query.Proof
                && (query.AsStaff ? payment.Id == query.Owner : order.Id == query.Owner && order.UserId == query.Actor)
            select new { proof.StorageKey, proof.MimeType, proof.OriginalFileName }).FirstOrDefaultAsync(cancellationToken);
        return found is null ? null : new ProofFileResponse(found.StorageKey, found.MimeType, ProofRules.SafeFileName(found.OriginalFileName));
    }
}

internal static class DownloadProofEndpoint
{
    private static readonly RateLimitPolicy Limit = new("proof-download", 30, TimeSpan.FromMinutes(1), PerAccount: true);

    public static void Map(RouteGroupBuilder group)
    {
        Map(group, "/orders/{id}/payment/proofs/{proofId}", asStaff: false, "downloadProof", "Download an own proof", AccessRoles.Customer);
        Map(group, "/admin/payments/{id}/proofs/{proofId}", asStaff: true, "adminDownloadProof", "Download any proof", AccessRoles.Operator, AccessRoles.Administrator);
    }

    private static void Map(RouteGroupBuilder group, string path, bool asStaff, string name, string summary, params string[] roles) =>
        group.MapGet(path, async (
                HttpContext context,
                string id,
                string proofId,
                IQueryHandler<DownloadProofQuery, ProofFileResponse?> handler,
                IProofStore proofs,
                CancellationToken cancellationToken) =>
            {
                if (WriteRequests.ReadId(context, id, out var owner) is { } badOwner)
                {
                    return badOwner;
                }

                if (WriteRequests.ReadId(context, proofId, out var proof) is { } badProof)
                {
                    return badProof;
                }

                var found = await handler.HandleAsync(new DownloadProofQuery(context.ActorId(), asStaff, owner, proof), cancellationToken);
                if (found is null)
                {
                    return ApiResults.NotFound(context, "Proof not found.");
                }

                var headers = context.Response.Headers;
                headers.ContentDisposition = $"inline; filename=\"{found.FileName}\"";
                headers.CacheControl = "private, no-store";
                headers.XContentTypeOptions = "nosniff";
                // El archivo lo subió un cliente: si un navegador lo abre como página, sin guiones ni acceso al origen (ADR-0018)
                headers.ContentSecurityPolicy = "sandbox";
                return Results.Stream(await proofs.OpenAsync(found.StorageKey, cancellationToken), found.MimeType);
            })
            .RequireRoles(roles)
            .RequireRateLimit(Limit)
            .WithName(name)
            .WithTags("Payments")
            .WithSummary(summary)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound);
}
