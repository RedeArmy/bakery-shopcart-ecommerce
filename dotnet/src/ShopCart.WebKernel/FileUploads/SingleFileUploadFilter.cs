using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ShopCart.WebKernel.FileUploads;

/// <summary>
/// Recibe un solo archivo de un campo, con los límites que ponía multer en Express: nada se acumula por encima del tamaño máximo y
/// los rechazos salen con la forma de la API. El tipo real del archivo lo comprueba después cada caso de uso, por sus bytes.
/// </summary>
public static class SingleFileUploadFilter
{
    // Margen para los campos de texto y los separadores que acompañan al archivo
    private const int Overhead = 64 * 1024;
    private const int MaxFields = 10;
    private const int MaxFieldLength = 4096;

    /// <param name="setting">La variable que puede bajar el tamaño máximo; nunca lo sube por encima de <paramref name="ceiling"/>.</param>
    public static TBuilder RequireSingleFileUpload<TBuilder>(this TBuilder builder, string field, string setting, int ceiling)
        where TBuilder : IEndpointConventionBuilder => builder.RequireFileUpload([field], setting, ceiling);

    /// <summary>Como el anterior, con un archivo como máximo en cada uno de los campos; el tope es por archivo.</summary>
    public static TBuilder RequireFileUpload<TBuilder>(this TBuilder builder, IReadOnlyList<string> fields, string setting, int ceiling)
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (invocation, next) =>
        {
            var context = invocation.HttpContext;
            if (!context.Request.HasFormContentType)
            {
                return await next(invocation);
            }

            var configured = context.RequestServices.GetRequiredService<IConfiguration>()[setting];
            var maxBytes = int.TryParse(configured, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value > 0
                ? Math.Min(value, ceiling)
                : ceiling;
            var total = (maxBytes * fields.Count) + Overhead;
            if (context.Request.ContentLength > total)
            {
                return TooLarge(context, maxBytes);
            }

            if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
            {
                size.MaxRequestBodySize = total;
            }

            context.Features.Set<IFormFeature>(new FormFeature(context.Request, new FormOptions
            {
                MultipartBodyLengthLimit = total,
                // Se queda en memoria: el contenedor no escribe en disco salvo en su volumen
                MemoryBufferThreshold = total,
                ValueCountLimit = MaxFields,
                ValueLengthLimit = MaxFieldLength,
            }));

            IFormCollection form;
            try
            {
                form = await context.Request.ReadFormAsync(context.RequestAborted);
            }
            catch (BadHttpRequestException exception) when (exception.StatusCode == StatusCodes.Status413PayloadTooLarge)
            {
                return TooLarge(context, maxBytes);
            }
            catch (InvalidDataException)
            {
                return Invalid(context, "Invalid upload");
            }
            catch (IOException) when (!context.RequestAborted.IsCancellationRequested)
            {
                return Invalid(context, "Invalid upload: the body is incomplete");
            }

            if (form.Files.Any(file => !fields.Contains(file.Name)) || form.Files.GroupBy(file => file.Name).Any(group => group.Count() > 1))
            {
                return Invalid(context, fields.Count == 1
                    ? $"Invalid upload: only one file, in the field {fields[0]}"
                    : $"Invalid upload: one file in each of the fields {string.Join(", ", fields)}");
            }

            return form.Files.Any(file => file.Length > maxBytes) ? TooLarge(context, maxBytes) : await next(invocation);
        });

    private static IResult TooLarge(HttpContext context, int maxBytes) =>
        ApiResults.Failure(context, StatusCodes.Status413PayloadTooLarge, "PAYLOAD_TOO_LARGE", $"The file exceeds {maxBytes} bytes");

    private static IResult Invalid(HttpContext context, string message) =>
        ApiResults.Failure(context, StatusCodes.Status400BadRequest, "VALIDATION_ERROR", message);
}
