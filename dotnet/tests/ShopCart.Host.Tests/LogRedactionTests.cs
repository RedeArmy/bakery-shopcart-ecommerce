// Credenciales de ejemplo y texto en español: no se revisan con el diccionario
// cspell:disable
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;
using ShopCart.Host.Infrastructure;
using ShopCart.WebKernel.Logging;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// La lista de redacción del registro: lo que se quita del texto, lo que se deja y que la consola del servicio pasa por ella.
/// </summary>
public sealed class LogRedactionTests
{
    // Los valores con forma de credencial son inventados y se arman por partes para que el escáner de secretos no los confunda con reales
    private const string Jwt = "eyJhbGciOiJIUzI1NiIsImtpZCI6Ik5RVWc4TVBoIn0" + "." + "eyJzdWIiOiI3Iiwicm9sZSI6IkFkbWluaXN0cmF0b3IifQ" + "." + "c2lnbmF0dXJlLWRlLXBydWViYS0xMjM0";

    [Theory]
    [InlineData("Authorization: Bearer abc.def.ghi-123456", "Authorization: [REDACTED]")]
    [InlineData("authorization: Basic dXNlcjpwYXNz", "authorization: [REDACTED]")]
    [InlineData("Cookie: refreshToken=abc123; theme=dark", "Cookie: [REDACTED]")]
    [InlineData("Set-Cookie: refreshToken=abc123; HttpOnly; Secure", "Set-Cookie: [REDACTED]")]
    [InlineData("X-Secret-Key: sk_" + "live_1234567890", "X-Secret-Key: [REDACTED]")]
    [InlineData("X-Public-Key: pk_" + "live_1234567890", "X-Public-Key: [REDACTED]")]
    [InlineData("Svix-Signature: v1,Zm9vYmFy", "Svix-Signature: [REDACTED]")]
    public void Credential_headers_lose_their_value_and_keep_their_name(string text, string expected) =>
        LogRedactor.Redact(text).ShouldBe(expected);

    [Fact]
    public void A_bearer_token_and_a_signed_token_are_removed_wherever_they_appear()
    {
        LogRedactor.Redact("Rejected Bearer abcdefghij1234 from 10.0.0.1").ShouldBe("Rejected Bearer [REDACTED] from 10.0.0.1");
        LogRedactor.Redact($"The token {Jwt} was refused").ShouldBe("The token [REDACTED] was refused");
        LogRedactor.Redact($"Request starting GET /api/v1/x?next={Jwt}").ShouldNotContain("eyJ");
    }

    [Theory]
    [InlineData("refreshToken=abc123; Path=/", "refreshToken=[REDACTED]; Path=/")]
    [InlineData("accessToken: abc123", "accessToken: [REDACTED]")]
    [InlineData("challengeToken=abc.def", "challengeToken=[REDACTED]")]
    [InlineData("password=hunter2&email=a@b.test", "password=[REDACTED]&email=a@b.test")]
    [InlineData("passwordHash: $argon2id$v=19$m=1$abc", "passwordHash: [REDACTED]")]
    [InlineData("secretKey=\"con espacios\"", "secretKey=[REDACTED]")]
    [InlineData("jwt_access_secret=abcdefgh", "jwt_access_secret=[REDACTED]")]
    [InlineData("JWT-ACCESS-SECRET-PREVIOUS: abcdefgh", "JWT-ACCESS-SECRET-PREVIOUS: [REDACTED]")]
    [InlineData("MFA_ENCRYPTION_KEY=abcdefgh", "MFA_ENCRYPTION_KEY=[REDACTED]")]
    [InlineData("""{"password":"hunter2","email":"a@b.test"}""", """{"password":[REDACTED],"email":"a@b.test"}""")]
    [InlineData("recoveryCodes=ABCDE-23456", "recoveryCodes=[REDACTED]")]
    public void Named_values_of_the_list_are_removed_in_every_form_they_take(string text, string expected) =>
        LogRedactor.Redact(text).ShouldBe(expected);

    [Fact]
    public void A_connection_string_loses_the_password_and_keeps_the_rest()
    {
        var redacted = LogRedactor.Redact("Server=db,1433;Database=ShopCart;User Id=shopcart_app;Password=Sup3rS3cret!;Encrypt=True");

        redacted.ShouldNotContain("Sup3rS3cret");
        redacted.ShouldContain("Server=db,1433");
        redacted.ShouldContain("Database=ShopCart");
        redacted.ShouldContain("Encrypt=True");
    }

    [Theory]
    [InlineData("userId=7 role=Administrator")]
    [InlineData("code=SECOND_FACTOR_INVALID status: 401")]
    [InlineData("Request finished HTTP/1.1 GET /api/v1/products - 200")]
    [InlineData("The sign-in of user 7 failed: ACCOUNT_LOCKED until 2026-12-19T10:00:00Z")]
    [InlineData("")]
    public void Ordinary_text_is_left_exactly_as_it_was(string text) => LogRedactor.Redact(text).ShouldBe(text);

    [Fact]
    public void The_value_of_a_sensitive_property_goes_even_where_the_text_has_no_name_for_it()
    {
        var properties = new List<KeyValuePair<string, object?>> { new("Token", "k9Zt-opaque-value"), new("UserId", 7) };

        LogRedactor.Redact("Issued k9Zt-opaque-value to user 7", properties).ShouldBe("Issued [REDACTED] to user 7");
    }

    [Fact]
    public void A_property_that_is_not_on_the_list_is_not_touched()
    {
        var properties = new List<KeyValuePair<string, object?>> { new("Email", "ana@example.test") };

        LogRedactor.Redact("Sign-in of ana@example.test", properties).ShouldBe("Sign-in of ana@example.test");
    }

    [Theory]
    [InlineData("refreshToken", true)]
    [InlineData("Refresh_Token", true)]
    [InlineData("refresh-token", true)]
    [InlineData("PASSWORD", true)]
    [InlineData("x-secret-key", true)]
    [InlineData("Set-Cookie", true)]
    [InlineData("idUser", false)]
    [InlineData("code", false)]
    [InlineData("tokenType", false)]
    public void Names_are_compared_without_case_or_separators(string name, bool sensitive) => LogRedactor.IsSensitive(name).ShouldBe(sensitive);

    [Fact]
    public void The_list_covers_what_the_express_logger_redacts()
    {
        // La lista de Express (backend/src/platform/logging): estas formas, normalizadas, tienen que estar aquí también
        foreach (var name in new[] { "authorization", "cookie", "x-secret-key", "x-public-key", "svix-signature", "password", "passwordHash", "refreshToken", "accessToken", "secretKey" })
        {
            LogRedactor.IsSensitive(name).ShouldBeTrue(name);
        }
    }

    private static string Write(LogLevel level, string category, int eventId, string message, Exception? exception = null)
    {
        using var writer = new StringWriter { NewLine = "\n" };
        var entry = new LogEntry<string>(level, category, new EventId(eventId), message, exception, static (state, _) => state);
        new RedactingConsoleFormatter().Write(in entry, null, writer);
        return writer.ToString();
    }

    [Fact]
    public void The_console_keeps_the_simple_format_and_redacts_the_message()
    {
        Write(LogLevel.Warning, "ShopCart.Test", 7, "Sign-in failed, Authorization: Bearer abcdefghij1234")
            .ShouldBe("warn: ShopCart.Test[7]\n      Sign-in failed, Authorization: [REDACTED]\n");
    }

    [Theory]
    [InlineData(LogLevel.Information, "info")]
    [InlineData(LogLevel.Error, "fail")]
    [InlineData(LogLevel.Critical, "crit")]
    public void The_level_prefix_is_the_one_the_log_readers_look_for(LogLevel level, string prefix) =>
        Write(level, "Category", 0, "text").ShouldStartWith($"{prefix}: Category[0]");

    [Fact]
    public void A_multi_line_message_stays_indented_under_its_header()
    {
        Write(LogLevel.Information, "Category", 1, "first\nsecond password=hunter2").ShouldBe("info: Category[1]\n      first\n      second password=[REDACTED]\n");
    }

    [Fact]
    public void An_exception_is_redacted_too()
    {
        var exception = new InvalidOperationException("Cannot open: Server=db;Password=Sup3rS3cret!;");

        var written = Write(LogLevel.Error, "Category", 0, "The connection failed", exception);

        written.ShouldContain("InvalidOperationException");
        written.ShouldContain("Password=[REDACTED]");
        written.ShouldNotContain("Sup3rS3cret");
    }

    [Fact]
    public void The_service_writes_its_console_through_the_redacting_formatter()
    {
        using var factory = new ApiFactory();

        var options = factory.Services.GetRequiredService<IOptionsMonitor<ConsoleLoggerOptions>>().CurrentValue;

        options.FormatterName.ShouldBe(RedactingConsoleFormatter.FormatterName);
        factory.Services.GetServices<ConsoleFormatter>().ShouldContain(formatter => formatter is RedactingConsoleFormatter);
    }

    // Con el registro de datos sensibles de EF Core activo, cada consulta escribe el valor de sus parámetros: hashes, tokens y contraseñas
    [Fact]
    public void No_source_file_turns_on_the_sensitive_data_logging_of_entity_framework()
    {
        var root = DatabaseScripts.RepositoryFile("dotnet", "src");
        var offenders = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{System.IO.Path.DirectorySeparatorChar}obj{System.IO.Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(file => File.ReadAllText(file).Contains("EnableSensitiveDataLogging", StringComparison.Ordinal))
            .ToList();

        offenders.ShouldBeEmpty();
    }
}
