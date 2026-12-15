namespace ShopCart.SharedKernel;

/// <summary>Manejador de un comando: cambia el estado y devuelve un resultado esperable (éxito o fallo del negocio).</summary>
public interface ICommandHandler<in TCommand, TResult>
{
    Task<Result<TResult>> HandleAsync(TCommand command, CancellationToken cancellationToken);
}
