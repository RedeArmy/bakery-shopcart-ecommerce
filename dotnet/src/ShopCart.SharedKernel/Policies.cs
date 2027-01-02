namespace ShopCart.SharedKernel;

/// <summary>
/// La versión vigente de los términos y políticas (TD-44). Quien se registra o confirma un pedido debe enviarla, y queda guardada con
/// la fecha. Al publicar textos nuevos se cambia aquí y en <c>frontend/src/shared/legal/version.ts</c>; una prueba compara ambos.
/// </summary>
public static class Policies
{
    public const string Version = "2027-01-01";

    public static readonly DomainError NotAccepted =
        new("TERMS_NOT_ACCEPTED", "The current terms must be accepted; send their version in termsVersion.");
}
