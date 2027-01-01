namespace ShopCart.Platform.Features;

/// <summary>El cuerpo de una ruta pública se lee con un máximo: quien envía de más no ocupa más memoria que la permitida.</summary>
internal static class BoundedBody
{
    /// <summary>Lee el cuerpo hasta el máximo; devuelve null si lo pasa, sin haber guardado más de lo permitido.</summary>
    public static async Task<byte[]?> ReadAtMostAsync(Stream stream, int maximum, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > maximum)
            {
                return null;
            }

            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken);
        }

        return buffer.ToArray();
    }
}
