using Microsoft.EntityFrameworkCore;
using ShopCart.PersistenceKernel;

namespace ShopCart.Identity.Infrastructure;

/// <summary>
/// El cambio de estado de una cuenta. No mapea entidades propias: el estado, el bloqueo y los tokens se cambian con sentencias, y
/// solo se anotan la cuenta que actúa y la bitácora. La cuenta de la aplicación solo puede actualizar de <c>dbo.Users</c> lo que
/// V0034 le concede (nunca el rol ni el hash).
/// </summary>
internal sealed class AccountAdministrationDbContext(DbContextOptions<AccountAdministrationDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.MapAuditedWrites();
}
