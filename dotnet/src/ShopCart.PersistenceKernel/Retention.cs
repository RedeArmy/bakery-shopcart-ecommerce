using System.Globalization;
using Microsoft.EntityFrameworkCore;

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

/// <summary>Los plazos de conservación, en <c>dbo.Configuration</c> (semilla S0006).</summary>
public static class Retention
{
    /// <summary>La fecha anterior a la cual se borra. Un valor ausente, que no sea un número o menor que uno usa el de por defecto.</summary>
    public static async Task<DateTime> RetentionCutoffAsync(
        this DbContext database, string key, int defaultDays, DateTime now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        var configured = await database.Database
            .SqlQuery<string>($"SELECT SettingValue AS Value FROM dbo.Configuration WHERE SettingKey = {key}")
            .ToListAsync(cancellationToken);
        var days = configured.Count == 1 && int.TryParse(configured[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value > 0
            ? value
            : defaultDays;
        return now.AddDays(-days);
    }
}
