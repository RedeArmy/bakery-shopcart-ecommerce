using Microsoft.EntityFrameworkCore;
using ShopCart.PersistenceKernel;

namespace ShopCart.Identity.Infrastructure;

/// <summary>Las sentencias de la recuperación de la cuenta (TD-42), en la transacción de la sesión.</summary>
internal sealed class AccountSecurityStore(SessionDbContext database)
{
    private static readonly AuditSubject Subject = new("Users", "User");

    /// <summary>La cuenta con ese correo que puede recibir un enlace: ni invitados ni cuentas desactivadas.</summary>
    public async Task<int?> FindActiveAccountAsync(string email, CancellationToken cancellationToken) =>
        (await database.Database
            .SqlQuery<int>($"SELECT IDUser AS Value FROM dbo.Users WHERE Email = {email} AND IsGuest = 0 AND IsActive = 1")
            .ToListAsync(cancellationToken)).Cast<int?>().SingleOrDefault();

    public Task EnqueueAsync(string kind, int userId, CancellationToken cancellationToken) => database.EnqueueAsync(kind, userId, cancellationToken);

    /// <summary>Anota el aviso salvo que ya haya uno igual reciente: nadie llena un buzón pidiendo enlaces.</summary>
    public Task EnqueueOnceAsync(string kind, int userId, CancellationToken cancellationToken) =>
        database.EnqueueUnlessRecentAsync(kind, userId, cancellationToken);

    /// <summary>Gasta el enlace y devuelve su cuenta; nulo si no sirve. El bloqueo impide gastarlo dos veces a la vez.</summary>
    public async Task<int?> UseTokenAsync(string purpose, string token, DateTime now, CancellationToken cancellationToken)
    {
        var hash = OneTimeToken.Hash(token);
        var users = await database.Database
            .SqlQuery<int>($"""
                SELECT t.IDUser AS Value
                FROM dbo.UserTokens AS t WITH (UPDLOCK, ROWLOCK)
                JOIN dbo.Users AS u ON u.IDUser = t.IDUser
                WHERE t.TokenHash = {hash} AND t.Purpose = {purpose} AND t.UsedAt IS NULL AND t.ExpiresAt > {now} AND u.IsActive = 1
                """)
            .ToListAsync(cancellationToken);
        if (users.Count == 0)
        {
            return null;
        }

        // Usar uno gasta los demás del mismo propósito
        await database.Database.ExecuteSqlAsync(
            $"UPDATE dbo.UserTokens SET UsedAt = {now} WHERE IDUser = {users[0]} AND Purpose = {purpose} AND UsedAt IS NULL", cancellationToken);
        return users[0];
    }

    /// <summary>Cambia la contraseña, cierra todas las sesiones, levanta el bloqueo y avisa al dueño.</summary>
    public async Task SetPasswordAsync(int userId, string passwordHash, DateTime now, CancellationToken cancellationToken)
    {
        await database.Database.ExecuteSqlAsync($"""
            UPDATE dbo.Users SET PasswordHash = {passwordHash}, TokenVersion = TokenVersion + 1, FailedAttempts = 0, LockedUntil = NULL
            WHERE IDUser = {userId}
            """, cancellationToken);
        await database.Database.ExecuteSqlAsync($"UPDATE dbo.RefreshTokens SET RevokedAt = {now} WHERE IDUser = {userId} AND RevokedAt IS NULL", cancellationToken);
        database.Record(userId, Subject, userId, "Update", null, new { Credential = "Changed" });
        await database.EnqueueAsync(OutboxKinds.PasswordChanged, userId, cancellationToken);
    }

    public Task MarkEmailVerifiedAsync(int userId, DateTime now, CancellationToken cancellationToken) =>
        database.Database.ExecuteSqlAsync(
            $"UPDATE dbo.Users SET EmailVerifiedAt = {now} WHERE IDUser = {userId} AND EmailVerifiedAt IS NULL", cancellationToken);
}
