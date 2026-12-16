using System.Text.Json.Serialization;

namespace ShopCart.WebKernel;

/// <summary>Cuerpo de error del contrato (<c>ErrorResponse</c> en openapi.yaml): el que ya entiende el frontend.</summary>
public sealed record ApiErrorBody(ApiErrorDetail Error);

public sealed record ApiErrorDetail(
    string Code,
    string Message,
    string RequestId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ValidationIssue>? Details = null);

/// <summary>Un campo de la solicitud que no cumple su regla.</summary>
public sealed record ValidationIssue(string Path, string Message);
