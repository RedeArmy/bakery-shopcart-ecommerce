namespace ShopCart.Identity.Infrastructure;

/// <summary>Las columnas de <c>dbo.Users</c> que la lista de cuentas muestra; nunca el hash de la contraseña.</summary>
internal sealed class UserRow
{
    public int Id { get; init; }

    public byte RoleId { get; init; }

    public string Email { get; init; } = string.Empty;

    public string FullName { get; init; } = string.Empty;

    public string? Phone { get; init; }

    public bool IsActive { get; init; }

    public DateTime? LockedUntil { get; init; }

    public DateTime CreatedAt { get; init; }

    public bool IsGuest { get; init; }
}

internal sealed class RoleRow
{
    public byte Id { get; init; }

    public string Name { get; init; } = string.Empty;
}
