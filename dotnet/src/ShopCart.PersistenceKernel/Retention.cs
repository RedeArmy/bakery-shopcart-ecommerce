namespace ShopCart.PersistenceKernel;

/// <summary>Cuánto se borra de una vez. Por lotes: un borrado enorme bloquearía tablas que cada solicitud usa.</summary>
/// <param name="Size">Filas por lote.</param>
/// <param name="Maximum">Lotes por ejecución: con un atraso enorme el trabajo termina y la siguiente ejecución sigue.</param>
public readonly record struct PurgeBatches(int Size, int Maximum)
{
    public static readonly PurgeBatches Default = new(1000, 50);

    /// <summary>Repite el borrado de un lote hasta que no quede nada o se llegue al tope.</summary>
    /// <returns>Filas borradas en total.</returns>
    public async Task<int> RunAsync(Func<Task<int>> deleteBatch)
    {
        ArgumentNullException.ThrowIfNull(deleteBatch);
        var total = 0;
        for (var batch = 0; batch < Maximum; batch++)
        {
            var deleted = await deleteBatch();
            if (deleted == 0)
            {
                break;
            }

            total += deleted;
        }

        return total;
    }
}
