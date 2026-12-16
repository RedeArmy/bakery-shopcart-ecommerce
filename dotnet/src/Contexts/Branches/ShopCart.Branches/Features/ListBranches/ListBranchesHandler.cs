using Microsoft.EntityFrameworkCore;
using ShopCart.Branches.Infrastructure;
using ShopCart.SharedKernel;

namespace ShopCart.Branches.Features.ListBranches;

/// <summary>
/// Las sucursales con sus pedidos abiertos: las activas para el público y, con <c>IncludeInactive</c>, también las desactivadas para la administración. Es una proyección directa, sin cargar entidades: una
/// consulta sin estado no necesita un agregado.
/// </summary>
internal sealed class ListBranchesHandler(BranchesDbContext database)
    : IQueryHandler<ListBranchesQuery, IReadOnlyList<BranchResponse>>
{
    public async Task<IReadOnlyList<BranchResponse>> HandleAsync(ListBranchesQuery query, CancellationToken cancellationToken) =>
        await database.Branches
            .AsNoTracking()
            .Where(branch => branch.IsActive || query.IncludeInactive)
            // Mismo orden que el procedimiento que reemplaza: activas primero, por nombre y luego por id
            .OrderByDescending(branch => branch.IsActive)
            .ThenBy(branch => branch.Name)
            .ThenBy(branch => branch.Id)
            .Select(branch => new BranchResponse(
                branch.Id,
                branch.Name,
                branch.Line1,
                branch.Municipality,
                branch.Department,
                branch.Phone,
                branch.OpeningHours,
                branch.IsActive,
                database.Orders.Count(order => order.BranchId == branch.Id && OpenStatuses.Contains(order.StatusId))))
            .ToListAsync(cancellationToken);

    // Pendiente de pago, pagado, en preparación y despachado: todavía hay alguien esperando recoger o recibir (S0002)
    private static readonly byte[] OpenStatuses = [1, 2, 3, 4];
}
