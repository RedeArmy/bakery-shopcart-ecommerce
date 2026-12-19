// cspell:ignore crit dbug trce
using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;
using ShopCart.WebKernel.Logging;

namespace ShopCart.Host.Infrastructure;

/// <summary>
/// El formato de consola del servicio: el mismo que el simple de .NET (<c>info: Categoría[evento]</c> y el mensaje en la línea siguiente),
/// para que nada que lea el registro cambie, pero con el texto y la excepción pasados por <see cref="LogRedactor"/> antes de escribirse.
/// Cada línea de la consola pasa por aquí, sea de la aplicación o de una biblioteca.
/// </summary>
internal sealed class RedactingConsoleFormatter() : ConsoleFormatter(FormatterName)
{
    public const string FormatterName = "shopcart";

    private const string Indent = "      ";

    public override void Write<TState>(in LogEntry<TState> logEntry, IExternalScopeProvider? scopeProvider, TextWriter textWriter)
    {
        var message = logEntry.Formatter?.Invoke(logEntry.State, logEntry.Exception);
        if (message is null && logEntry.Exception is null)
        {
            return;
        }

        var properties = logEntry.State as IEnumerable<KeyValuePair<string, object?>>;
        textWriter.Write(Level(logEntry.LogLevel));
        textWriter.Write(": ");
        textWriter.Write(logEntry.Category);
        textWriter.Write('[');
        textWriter.Write(logEntry.EventId.Id.ToString(CultureInfo.InvariantCulture));
        textWriter.WriteLine(']');

        if (message is not null)
        {
            WriteIndented(textWriter, LogRedactor.Redact(message, properties));
        }

        if (logEntry.Exception is not null)
        {
            WriteIndented(textWriter, LogRedactor.Redact(logEntry.Exception.ToString(), properties));
        }
    }

    private static void WriteIndented(TextWriter writer, string text)
    {
        // Cada línea del mensaje, con \n o \r\n, queda bajo su encabezado con la misma sangría
        foreach (var line in text.ReplaceLineEndings("\n").Split('\n'))
        {
            writer.Write(Indent);
            writer.WriteLine(line);
        }
    }

    private static string Level(LogLevel level) => level switch
    {
        LogLevel.Trace => "trce",
        LogLevel.Debug => "dbug",
        LogLevel.Information => "info",
        LogLevel.Warning => "warn",
        LogLevel.Error => "fail",
        LogLevel.Critical => "crit",
        _ => "none",
    };
}
