using System.Collections.Concurrent;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ShopCart.Host.Infrastructure;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>Cuando el cliente abandona la solicitud (499 en nginx), la consulta cancelada no es un error del servicio.</summary>
[Trait("Category", "Database")]
public sealed class ClientCancellationTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task A_query_cancelled_because_the_client_left_is_not_logged_as_a_failure()
    {
        var cancellation = TestContext.Current.CancellationToken;
        using var logs = new CapturingLoggerProvider();
        var finished = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var factory = new DatabaseApiFactory(database.ConnectionString).WithWebHostBuilder(builder => builder
            .ConfigureLogging(logging => logging.AddProvider(logs))
            .ConfigureTestServices(services => services.AddSingleton<IStartupFilter>(new CompletionProbe(finished))));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Sign());

        // Un cambio de esquema sin confirmar deja al reporte esperando: así se cancela con la consulta en marcha
        await using var blocker = new SqlConnection(database.ConnectionString);
        await blocker.OpenAsync(cancellation);
        await using var transaction = (SqlTransaction)await blocker.BeginTransactionAsync(cancellation);
        await using (var alter = new SqlCommand("ALTER TABLE dbo.Orders ADD CancellationProbe INT NULL", blocker, transaction))
        {
            await alter.ExecuteNonQueryAsync(cancellation);
        }

        using var leaving = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        var request = client.GetAsync("/api/v1/admin/dashboard/top-products", leaving.Token);
        await WaitUntilBlockedBy(blocker.ServerProcessId, cancellation);
        await leaving.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => request);
        var status = await finished.Task.WaitAsync(Patience, cancellation);
        await transaction.RollbackAsync(cancellation);

        status.ShouldBe(StatusCodes.Status499ClientClosedRequest);
        logs.Failures.ShouldBeEmpty();
    }

    // La comprobación de la cuenta va antes del endpoint: un fallo suyo lo registra la autenticación, no el manejador de cancelaciones
    [Fact]
    public async Task Leaving_while_the_account_of_the_token_is_being_checked_is_not_logged_as_a_failure()
    {
        var cancellation = TestContext.Current.CancellationToken;
        using var logs = new CapturingLoggerProvider();
        var finished = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var factory = new DatabaseApiFactory(database.ConnectionString).WithWebHostBuilder(builder => builder
            .ConfigureLogging(logging => logging.AddProvider(logs))
            .ConfigureTestServices(services => services.AddSingleton<IStartupFilter>(new CompletionProbe(finished))));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Sign());

        await using var blocker = new SqlConnection(database.ConnectionString);
        await blocker.OpenAsync(cancellation);
        await using var transaction = (SqlTransaction)await blocker.BeginTransactionAsync(cancellation);
        await using (var alter = new SqlCommand("ALTER TABLE dbo.Users ADD CancellationProbe INT NULL", blocker, transaction))
        {
            await alter.ExecuteNonQueryAsync(cancellation);
        }

        using var leaving = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        var request = client.GetAsync("/api/v1/admin/dashboard/top-products", leaving.Token);
        await WaitUntilBlockedBy(blocker.ServerProcessId, cancellation);
        await leaving.CancelAsync();
        // El bloqueo se suelta antes de esperar al cliente: la comprobación no se corta y termina cuando puede leer
        await transaction.RollbackAsync(cancellation);
        await Should.ThrowAsync<OperationCanceledException>(() => request);

        await finished.Task.WaitAsync(Patience, cancellation);
        logs.Failures.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_real_sql_error_is_not_hidden_even_if_the_client_left()
    {
        var error = await Should.ThrowAsync<SqlException>(() => Execute("RAISERROR('boom', 16, 1)"));
        using var aborted = new CancellationTokenSource();
        await aborted.CancelAsync();

        var handled = await new ClientCancellationExceptionHandler().TryHandleAsync(
            new DefaultHttpContext { RequestAborted = aborted.Token }, error, TestContext.Current.CancellationToken);

        handled.ShouldBeFalse();
    }

    private async Task Execute(string sql)
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    private async Task WaitUntilBlockedBy(int session, CancellationToken cancellation)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        patience.CancelAfter(Patience);
        await using var connection = new SqlConnection(database.ConnectionString);
        await connection.OpenAsync(patience.Token);
        await using var command = new SqlCommand("SELECT COUNT(*) FROM sys.dm_exec_requests WHERE blocking_session_id = @session", connection);
        command.Parameters.AddWithValue("@session", session);
        while ((int)(await command.ExecuteScalarAsync(patience.Token)) == 0)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(50), patience.Token);
        }
    }

    /// <summary>Envuelve toda la tubería para saber cuándo terminó el servidor y con qué estado.</summary>
    private sealed class CompletionProbe(TaskCompletionSource<int> finished) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, following) =>
            {
                try
                {
                    await following(context);
                }
                finally
                {
                    finished.TrySetResult(context.Response.StatusCode);
                }
            });
            next(app);
        };
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Failures { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                Failures.Enqueue($"{formatter(state, exception)} {exception}");
            }
        }

        public void Dispose()
        {
        }
    }
}
