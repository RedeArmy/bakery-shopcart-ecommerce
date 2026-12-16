namespace ShopCart.SharedKernel;

/// <summary>Página de un listado paginado por el servidor: la página empieza en 1 y <c>Total</c> cuenta el resultado completo.</summary>
public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int Size, int Total);
