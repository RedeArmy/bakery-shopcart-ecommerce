using Microsoft.AspNetCore.Http;

namespace ShopCart.WebKernel;

/// <summary>Respuestas de error con la forma del contrato. El identificador de la solicitud lo pone el Host antes de llegar aquí.</summary>
public static class ApiResults
{
    public const string RequestIdHeader = "X-Request-Id";

    public static IResult NotFound(HttpContext context, string message) =>
        Error(context, StatusCodes.Status404NotFound, "NOT_FOUND", message);

    public static IResult ValidationFailed(HttpContext context, IReadOnlyList<ValidationIssue> issues) =>
        Results.Json(
            new ApiErrorBody(new ApiErrorDetail("VALIDATION_ERROR", "Request validation failed", RequestId(context), issues)),
            statusCode: StatusCodes.Status400BadRequest);

    public static IResult Unauthenticated(HttpContext context) =>
        Error(context, StatusCodes.Status401Unauthorized, "UNAUTHENTICATED", "Authentication is required");

    public static IResult TokenInvalid(HttpContext context) =>
        Error(context, StatusCodes.Status401Unauthorized, "TOKEN_INVALID", "The access token is invalid or expired");

    public static IResult Forbidden(HttpContext context) =>
        Error(context, StatusCodes.Status403Forbidden, "FORBIDDEN", "The role is not allowed to do this");

    /// <summary>Un parámetro que la base de datos rechazaría (<c>INVALID_PARAMETER</c>, el 50400 de los procedimientos que reemplaza).</summary>
    public static IResult InvalidParameter(HttpContext context, string message) =>
        Error(context, StatusCodes.Status400BadRequest, "INVALID_PARAMETER", message);

    public static IResult TooManyRequests(HttpContext context) =>
        Error(context, StatusCodes.Status429TooManyRequests, "RATE_LIMITED", "Too many requests, try again later");

    public static IResult InvalidJson(HttpContext context) =>
        Error(context, StatusCodes.Status400BadRequest, "INVALID_JSON", "Malformed JSON body");

    /// <summary>Un fallo con un código estable propio de un caso de uso, con datos extra si el cliente los necesita (<c>details</c>).</summary>
    public static IResult Failure(HttpContext context, int status, string code, string message, object? details = null) =>
        Error(context, status, code, message, details);

    private static IResult Error(HttpContext context, int status, string code, string message, object? details = null) =>
        Results.Json(new ApiErrorBody(new ApiErrorDetail(code, message, RequestId(context), details)), statusCode: status);

    private static string RequestId(HttpContext context) =>
        context.Response.Headers[RequestIdHeader].ToString() is { Length: > 0 } id ? id : context.TraceIdentifier;
}
