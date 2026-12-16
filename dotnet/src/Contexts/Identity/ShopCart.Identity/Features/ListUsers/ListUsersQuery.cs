namespace ShopCart.Identity.Features.ListUsers;

/// <summary>Los filtros ya validados de la lista de cuentas. Un filtro nulo no filtra.</summary>
public sealed record ListUsersQuery(string? Search, byte? RoleId, bool? IsActive, int Page, int Size);
