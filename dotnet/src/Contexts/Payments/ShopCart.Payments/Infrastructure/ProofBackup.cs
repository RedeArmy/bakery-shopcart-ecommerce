namespace ShopCart.Payments.Infrastructure;

/// <summary>
/// Copia los comprobantes a una carpeta, cada uno con su clave como nombre. Solo añade: lo que ya está copiado no se vuelve a leer y nada
/// se borra de la copia aunque desaparezca del almacén (ADR-0049).
/// </summary>
internal static class ProofBackup
{
    public static async Task<(int Copied, int Present)> CopyAsync(IProofStore store, string folder, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(folder);
        var copied = 0;
        var present = 0;
        // Con un día de margen, ningún archivo queda fuera por la diferencia entre relojes
        foreach (var key in await store.KeysOlderThanAsync(DateTime.UtcNow.AddDays(1), cancellationToken))
        {
            var target = Path.Combine(folder, ProofKey.Require(key));
            if (File.Exists(target))
            {
                present++;
                continue;
            }

            // A medias no cuenta como copiado: se escribe aparte y se renombra al terminar
            var partial = target + ".part";
            await using (var source = await store.OpenAsync(key, cancellationToken))
            await using (var destination = File.Create(partial))
            {
                await source.CopyToAsync(destination, cancellationToken);
            }

            File.Move(partial, target);
            copied++;
        }

        return (copied, present);
    }
}
