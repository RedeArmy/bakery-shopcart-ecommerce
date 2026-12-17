namespace ShopCart.WebKernel.Idempotency;

/// <summary>De quién es la llave y para qué operación: dos personas, o dos rutas, pueden usar la misma sin chocar.</summary>
public sealed record IdempotencyIdentity(string Scope, string Method, string Route, string Key);

public enum IdempotencyOutcome
{
    /// <summary>La solicitud debe ejecutarse (primera vez, reintento tras un fallo o una abandonada que se retoma).</summary>
    Execute,
    Replay,
    InProgress,
    Mismatch,
}

public sealed record IdempotencyBegin(IdempotencyOutcome Outcome, int? HttpStatus = null, string? ResponseBody = null, int? RetryAfterSeconds = null);

/// <summary>Puerto del primer nivel de idempotencia (ADR-0004), sobre la misma tabla y con las mismas reglas que Express.</summary>
public interface IIdempotencyStore
{
    Task<IdempotencyBegin> BeginAsync(IdempotencyIdentity identity, string requestHash, CancellationToken cancellationToken);

    Task CompleteAsync(IdempotencyIdentity identity, int httpStatus, string body, CancellationToken cancellationToken);

    Task FailAsync(IdempotencyIdentity identity, CancellationToken cancellationToken);
}
