using ShopCart.SharedKernel;

namespace ShopCart.Host.Infrastructure;

/// <summary>Borra las ventanas del límite de tasa que ya terminaron: una nueva solicitud las reiniciaría igual.</summary>
internal sealed class RateLimitPurge(IConfiguration configuration, IClock clock, ILogger<RateLimitPurge> log)
    : ExpiredRowsPurge(
        configuration, clock, log, "DELETE TOP (@Batch) FROM dbo.RateLimitWindows WHERE ResetAt <= @Now", "rate limit windows");
