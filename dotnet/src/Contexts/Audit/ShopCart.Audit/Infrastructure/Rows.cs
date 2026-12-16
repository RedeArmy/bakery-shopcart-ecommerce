namespace ShopCart.Audit.Infrastructure;

internal sealed class AuditLogRow
{
    public long Id { get; init; }

    public string Module { get; init; } = string.Empty;

    public string EntityName { get; init; } = string.Empty;

    public string EntityKey { get; init; } = string.Empty;

    public string Action { get; init; } = string.Empty;

    public string? PreviousValue { get; init; }

    public string? NewValue { get; init; }

    public int? UserId { get; init; }

    public DateTime CreatedAt { get; init; }
}

/// <summary>De <c>dbo.Users</c> solo el nombre de quien hizo el cambio: es lo único que la bitácora muestra de él.</summary>
internal sealed class AuthorRow
{
    public int Id { get; init; }

    public string FullName { get; init; } = string.Empty;
}
