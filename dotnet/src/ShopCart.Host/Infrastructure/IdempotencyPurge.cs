using ShopCart.SharedKernel;

namespace ShopCart.Host.Infrastructure;

/// <summary>
/// Borra las llaves de idempotencia vencidas (antes <c>SP_Idempotency_PurgeExpired</c>), también las que quedaron en proceso: a las 24
/// horas una solicitud está abandonada sin duda.
/// </summary>
internal sealed class IdempotencyPurge(IConfiguration configuration, ApplicationDatabase database, IClock clock, ILogger<IdempotencyPurge> log)
    : ExpiredRowsPurge(
        configuration, database, clock, log, "DELETE TOP (@Batch) FROM dbo.VW_Purge_IdempotentRequests", "idempotency keys");
