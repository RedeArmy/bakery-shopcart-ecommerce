using System.Text.RegularExpressions;

namespace ShopCart.Payments.Infrastructure;

/// <summary>
/// Dónde viven los comprobantes (ADR-0018): siempre en privado y bajo una clave que genera el servidor. La base de datos solo guarda la
/// clave. Los huérfanos los borra <see cref="OrphanProofSweep"/>.
/// </summary>
internal interface IProofStore
{
    /// <summary>Guarda el contenido y devuelve su clave. Nunca sobrescribe.</summary>
    Task<string> SaveAsync(byte[] content, CancellationToken cancellationToken);

    /// <summary>El contenido, para quien ya se comprobó que puede verlo.</summary>
    Task<Stream> OpenAsync(string key, CancellationToken cancellationToken);

    Task RemoveAsync(string key, CancellationToken cancellationToken);

    /// <summary>Las claves guardadas antes de la fecha. Lo que no tenga forma de clave no es un comprobante y no se toca.</summary>
    Task<IReadOnlyList<string>> KeysOlderThanAsync(DateTime cutoff, CancellationToken cancellationToken);
}

/// <summary>La forma de una clave: un UUID. El nombre que eligió el cliente jamás forma parte de una ruta.</summary>
internal static partial class ProofKey
{
    public static string New() => Guid.NewGuid().ToString("D");

    public static bool IsValid(string name) => Format().IsMatch(name);

    public static string Require(string key) => IsValid(key) ? key : throw new InvalidOperationException("Invalid storage key");

    [GeneratedRegex("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$")]
    private static partial Regex Format();
}
