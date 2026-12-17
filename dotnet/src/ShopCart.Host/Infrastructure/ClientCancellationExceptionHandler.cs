using Microsoft.AspNetCore.Diagnostics;
using Microsoft.Data.SqlClient;

namespace ShopCart.Host.Infrastructure;

/// <summary>
/// Cuando el cliente abandona la solicitud, SqlClient no lanza <see cref="OperationCanceledException"/> sino una
/// <see cref="SqlException"/>, y el middleware de excepciones la registraría como un fallo. Al darla por atendida aquí
/// responde 499 y no la registra como error.
/// </summary>
internal sealed class ClientCancellationExceptionHandler : IExceptionHandler
{
    public ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (!httpContext.RequestAborted.IsCancellationRequested || !IsCancellation(exception))
        {
            return ValueTask.FromResult(false);
        }

        httpContext.Response.StatusCode = StatusCodes.Status499ClientClosedRequest;
        return ValueTask.FromResult(true);
    }

    // Una cancelación solo trae errores del propio cliente (número 0, gravedad 11). Un error del servidor tiene otro número y
    // una conexión rota otra gravedad: esos se siguen registrando. EF puede envolver la SqlException al guardar.
    private static bool IsCancellation(Exception exception) =>
        exception.GetBaseException() is SqlException sql && sql.Errors.Cast<SqlError>().All(error => error is { Number: 0, Class: 11 });
}
