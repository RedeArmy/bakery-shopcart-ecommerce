namespace ShopCart.SharedKernel;

/// <summary>Manejador de una consulta: no cambia el estado del sistema.</summary>
public interface IQueryHandler<in TQuery, TResult>
{
    Task<TResult> HandleAsync(TQuery query, CancellationToken cancellationToken);
}
