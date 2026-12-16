namespace ShopCart.Audit.Features.QueryAuditLog;

/// <summary>
/// Un renglón de la bitácora (<c>AuditEntry</c> en openapi.yaml). El identificador viaja como texto porque la columna es BIGINT, y los
/// valores anterior y nuevo como el JSON en texto que la base guarda.
/// </summary>
public sealed record AuditEntryResponse(
    string IdAuditLog,
    string Module,
    string EntityName,
    string EntityKey,
    string Action,
    string? PreviousValue,
    string? NewValue,
    int? IdUser,
    string? UserName,
    string CreatedAt);
