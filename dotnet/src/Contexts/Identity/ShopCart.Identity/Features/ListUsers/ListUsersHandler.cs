using Microsoft.EntityFrameworkCore;
using ShopCart.Identity.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;

namespace ShopCart.Identity.Features.ListUsers;

/// <summary>
/// Las cuentas de la lista del administrador, de la más reciente a la más antigua. Los invitados no se gestionan como usuarios (sus
/// pedidos se ven en la lista de pedidos). El texto se busca con <c>Contains</c>, que la base traduce a CHARINDEX: lo que escribe quien
/// busca no se interpreta como patrón.
/// </summary>
internal sealed class ListUsersHandler(IdentityDbContext database)
    : IQueryHandler<ListUsersQuery, PagedResult<UserAccountResponse>>
{
    public async Task<PagedResult<UserAccountResponse>> HandleAsync(ListUsersQuery query, CancellationToken cancellationToken)
    {
        var search = query.Search;
        var roleId = query.RoleId;
        var isActive = query.IsActive;

        var filtered = database.Users.Where(user =>
            !user.IsGuest
            && (search == null || user.Email.Contains(search) || user.FullName.Contains(search))
            && (roleId == null || user.RoleId == roleId)
            && (isActive == null || user.IsActive == isActive));

        var total = await filtered.CountAsync(cancellationToken);
        var rows = await (
            from user in filtered
            join role in database.Roles on user.RoleId equals role.Id
            orderby user.CreatedAt descending, user.Id descending
            select new { user.Id, user.Email, user.FullName, user.Phone, user.RoleId, RoleName = role.Name, user.IsActive, user.LockedUntil, user.CreatedAt })
            .Skip((query.Page - 1) * query.Size)
            .Take(query.Size)
            .ToListAsync(cancellationToken);

        var items = rows
            .Select(row => new UserAccountResponse(
                row.Id,
                row.Email,
                row.FullName,
                row.Phone,
                row.RoleId,
                row.RoleName,
                row.IsActive,
                ApiDates.Instant(row.LockedUntil),
                ApiDates.Instant(row.CreatedAt)))
            .ToList();
        return new PagedResult<UserAccountResponse>(items, query.Page, query.Size, total);
    }
}
