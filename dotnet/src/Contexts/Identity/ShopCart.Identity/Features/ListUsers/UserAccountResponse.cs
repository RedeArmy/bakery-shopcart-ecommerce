namespace ShopCart.Identity.Features.ListUsers;

/// <summary>Una cuenta de la lista del administrador (<c>UserAccount</c> en openapi.yaml). Las fechas ya van como las escribe Express.</summary>
public sealed record UserAccountResponse(
    int IdUser,
    string Email,
    string FullName,
    string? Phone,
    int IdRole,
    string RoleName,
    bool IsActive,
    string? LockedUntil,
    string CreatedAt);
