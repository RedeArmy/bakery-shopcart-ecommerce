namespace ShopCart.WebKernel.Authentication;

/// <summary>
/// Si un token de acceso sigue valiendo para su cuenta: la cuenta está activa y la versión del token es la actual. Desactivar la cuenta,
/// cerrar sesión o reutilizar un token de refresco suben la versión y dejan sin efecto los tokens que ya salieron.
/// </summary>
/// <remarks>
/// No recibe la cancelación de la solicitud: cortar esta consulta cuando el cliente se marcha hace que SqlClient lance un error que la
/// autenticación registra como fallo del servicio. Es una lectura por clave primaria, limitada por el tiempo máximo de la orden.
/// </remarks>
public interface IAccessTokenState
{
    Task<bool> IsCurrentAsync(int userId, int version);
}
