namespace ShopCart.SharedKernel;

/// <summary>Un fallo esperable del negocio, con un código estable que la API traduce a su respuesta.</summary>
public sealed record DomainError(string Code, string Message);
