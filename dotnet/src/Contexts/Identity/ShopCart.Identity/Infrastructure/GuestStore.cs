using Microsoft.EntityFrameworkCore;
using ShopCart.Identity.Domain;

namespace ShopCart.Identity.Infrastructure;

/// <summary>Una cuenta de invitado nueva. Las demás columnas toman su valor por defecto en la base.</summary>
internal sealed class GuestRow
{
    public int Id { get; set; }

    public byte RoleId { get; init; }

    public string Email { get; init; } = string.Empty;

    public string PasswordHash { get; init; } = string.Empty;

    public string FullName { get; init; } = string.Empty;

    public bool IsGuest { get; init; }
}

/// <summary>
/// Las cuentas de invitado, aparte de los demás contextos. La cuenta de la aplicación entra por una vista que solo admite invitados
/// (V0036), así que la base rechaza cualquier otro rol o una contraseña que sí sirva, y por ella solo puede cambiar el contacto de un invitado.
/// </summary>
internal sealed class GuestDbContext(DbContextOptions<GuestDbContext> options) : DbContext(options)
{
    public DbSet<GuestRow> Accounts => Set<GuestRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<GuestRow>(account =>
        {
            // EF solo persiste entidades mapeadas a una tabla: se le da el nombre de la vista, que acepta el INSERT como una tabla
            account.ToTable("VW_Guest_Accounts", "dbo", table => table.ExcludeFromMigrations());
            account.HasKey(row => row.Id);
            account.Property(row => row.Id).HasColumnName("IDUser");
            account.Property(row => row.RoleId).HasColumnName("IDRole");
        });
}

internal sealed class GuestStore(GuestDbContext database)
{
    /// <summary>
    /// Crea la cuenta de invitado y su primer token de refresco en una sola transacción: no queda una cuenta sin sesión. El correo es
    /// obligatorio en la tabla y único entre cuentas reales, así que el invitado recibe uno inventado de un dominio reservado; el verdadero
    /// se guarda al pedir sus datos de contacto.
    /// </summary>
    public Task<(int Id, string Email)> CreateWithSessionAsync(IssuedRefreshToken token, CancellationToken cancellationToken) =>
        database.Database.CreateExecutionStrategy().ExecuteAsync(async cancel =>
        {
            // Si la estrategia reintenta, la fila de un intento anterior no debe quedar pendiente en el contexto
            database.ChangeTracker.Clear();
            await using var transaction = await database.Database.BeginTransactionAsync(cancel);
            var row = new GuestRow
            {
                RoleId = RegistrationRules.CustomerRole,
                Email = GuestRules.NewPlaceholderEmail(),
                PasswordHash = GuestRules.NeverMatchingHash,
                FullName = GuestRules.PlaceholderName,
                IsGuest = true,
            };
            database.Accounts.Add(row);
            await database.SaveChangesAsync(cancel);
            await database.Database.ExecuteSqlAsync($"""
                INSERT INTO dbo.RefreshTokens (IDUser, IDFamily, TokenHash, ExpiresAt) VALUES ({row.Id}, {Guid.NewGuid()}, {token.Hash}, {token.ExpiresAt})
                """, cancel);
            await transaction.CommitAsync(cancel);
            return (row.Id, row.Email);
        }, cancellationToken);

    /// <summary>
    /// Guarda el contacto del invitado. Una sola sentencia comprueba y escribe: si entre la comprobación y el cambio alguien registrara
    /// ese correo, no habría una ventana. Devuelve falso si el correo es de una cuenta registrada o la cuenta ya no es de invitado.
    /// </summary>
    public async Task<bool> SetContactAsync(int id, string email, string fullName, string? phone, CancellationToken cancellationToken) =>
        await database.Database.ExecuteSqlAsync($"""
            UPDATE dbo.VW_Guest_Accounts SET Email = {email}, FullName = {fullName}, Phone = {phone}
            WHERE IDUser = {id} AND NOT EXISTS (SELECT 1 FROM dbo.Users WHERE Email = {email} AND IsGuest = 0)
            """, cancellationToken) == 1;
}
