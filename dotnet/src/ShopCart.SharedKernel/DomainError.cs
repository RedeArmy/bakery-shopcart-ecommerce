namespace ShopCart.SharedKernel;

/// <summary>Un fallo esperable del negocio, con un código estable que la API traduce a su respuesta.</summary>
/// <param name="Code">El código estable que ve el cliente.</param>
/// <param name="Message">El texto del error, en inglés como el resto de la API.</param>
/// <param name="Details">Datos extra que el cliente necesita para reaccionar (por ejemplo, hasta cuándo está bloqueada una cuenta).</param>
public sealed record DomainError(string Code, string Message, object? Details = null);
