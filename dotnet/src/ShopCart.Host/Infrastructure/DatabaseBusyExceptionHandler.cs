using Microsoft.AspNetCore.Diagnostics;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Storage;
using ShopCart.WebKernel;

namespace ShopCart.Host.Infrastructure;

/// <summary>
/// Un bloqueo que no se libera a tiempo, un interbloqueo que sobrevivió a los reintentos o una consulta que agotó su tiempo no son un
/// fallo del código: la base está ocupada. Se responde 503 con <c>Retry-After</c> para que el cliente reintente, y no un 500 que
/// parecería un error del servicio. Lo mismo vale cuando el propio servicio no da abasto (<see cref="ServiceBusyException"/>).
/// </summary>
internal sealed class DatabaseBusyExceptionHandler(ILogger<DatabaseBusyExceptionHandler> logger) : IExceptionHandler
{
    private const int Deadlock = 1205;
    private const int LockTimeout = 1222;
    private const int CommandTimeout = -2;

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (!IsBusy(exception))
        {
            return false;
        }

        logger.LogWarning(exception, "The service was too busy to answer {Method} {Path}", httpContext.Request.Method, httpContext.Request.Path.Value);
        httpContext.Response.Headers.RetryAfter = "1";
        await ApiResults.Failure(httpContext, StatusCodes.Status503ServiceUnavailable, "SERVICE_BUSY", "The service is busy, try again in a moment.")
            .ExecuteAsync(httpContext);
        return true;
    }

    internal static bool IsBusy(Exception exception) =>
        exception is RetryLimitExceededException or ServiceBusyException
        || exception.GetBaseException() is SqlException sql && sql.Errors.Cast<SqlError>().Any(error => error.Number is Deadlock or LockTimeout or CommandTimeout);
}
