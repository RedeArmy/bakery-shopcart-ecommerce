using System.Reflection;

namespace ShopCart.Host.Tests;

/// <summary>
/// El arranque de una aplicación mal configurada, ejecutando su punto de entrada. Con <c>WebApplicationFactory</c> es una carrera: la
/// fábrica arranca el Host desde otro hilo y, si <c>RunAsync</c> ya falló y liberó los servicios, llega un
/// <see cref="ObjectDisposedException"/> en lugar del error de configuración.
/// </summary>
internal static class FailedStart
{
    // Solo para que una configuración que sí arranque haga fallar la prueba en vez de dejarla esperando
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(1);

    public static Task RunAsync(params (string Key, string Value)[] settings)
    {
        // Lo mismo que pone DatabaseApiFactory para que el Host arranque; lo que se pasa después gana
        (string Key, string Value)[] valid =
        [
            ("environment", "Development"),
            ("urls", "http://127.0.0.1:0"),
            ("ConnectionStrings:ShopCart", "Server=unused;Database=unused;User Id=unused;Password=unused"),
            ("JWT_ACCESS_SECRET", TestTokens.Secret),
            ("JWT_REFRESH_PEPPER", TestTokens.Pepper),
            ("MFA_ENCRYPTION_KEY", TestTokens.MfaKey),
            ("BREACHED_PASSWORD_CHECK", "off"),
            ("PAYMENT_PROOFS_DIR", Path.Combine(Path.GetTempPath(), "shopcart-proofs-tests", "startup")),
            ("JOBS_ENABLED", "false"),
        ];
        string[] arguments = [.. valid.Concat(settings).Select(setting => $"--{setting.Key}={setting.Value}")];
        var entryPoint = typeof(Program).Assembly.EntryPoint!;
        return Task
            .Run(() => entryPoint.Invoke(null, BindingFlags.DoNotWrapExceptions, null, [arguments], null))
            .WaitAsync(Patience);
    }
}
