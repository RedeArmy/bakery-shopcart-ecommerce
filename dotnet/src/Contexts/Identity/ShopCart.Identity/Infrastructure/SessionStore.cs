using Microsoft.EntityFrameworkCore;

namespace ShopCart.Identity.Infrastructure;

/// <summary>Lo que hace falta de una cuenta para comprobar una contraseña.</summary>
internal sealed record Credentials(int Id, string RoleName, string Email, string PasswordHash, string FullName, string? Phone, bool IsActive, DateTime? LockedUntil, int TokenVersion, bool EmailVerified);

/// <summary>El perfil de una cuenta: lo que muestra el contrato (<c>UserProfile</c>), sin el hash.</summary>
internal sealed record ProfileRow(int Id, string RoleName, string Email, string FullName, string? Phone, bool IsActive, bool IsGuest, int TokenVersion, bool EmailVerified = false);

/// <summary>Un token de refresco guardado, tal como está ahora.</summary>
internal sealed record StoredRefreshToken(long Id, int UserId, Guid Family, DateTime? RevokedAt, DateTime ExpiresAt);

/// <summary>Cómo terminó una rotación (los mismos resultados que devolvía <c>SP_Tokens_Rotate</c>).</summary>
internal enum RotateOutcome
{
    Rotated,
    NotFound,
    Expired,
    UserInactive,
    ReuseDetected,
}

/// <summary>
/// Las sentencias de las sesiones, que antes eran <c>SP_Users_*</c> y <c>SP_Tokens_*</c>. Todas van parametrizadas. La hora la pone quien
/// llama (el reloj del servicio), no la base de datos.
/// </summary>
internal sealed class SessionStore(SessionDbContext database)
{
    public async Task<Credentials?> FindCredentialsAsync(string email, CancellationToken cancellationToken) =>
        (await database.Database
            .SqlQuery<Credentials>($"""
                SELECT u.IDUser AS Id, r.Name AS RoleName, u.Email, u.PasswordHash, u.FullName, u.Phone, u.IsActive, u.LockedUntil, u.TokenVersion,
                    CAST(CASE WHEN u.EmailVerifiedAt IS NULL THEN 0 ELSE 1 END AS BIT) AS EmailVerified
                FROM dbo.Users AS u JOIN dbo.Roles AS r ON r.IDRole = u.IDRole
                WHERE u.Email = {email} AND u.IsGuest = 0
                """)
            .ToListAsync(cancellationToken)).SingleOrDefault();

    public async Task<Credentials?> FindCredentialsByIdAsync(int id, CancellationToken cancellationToken) =>
        (await database.Database
            .SqlQuery<Credentials>($"""
                SELECT u.IDUser AS Id, r.Name AS RoleName, u.Email, u.PasswordHash, u.FullName, u.Phone, u.IsActive, u.LockedUntil, u.TokenVersion,
                    CAST(CASE WHEN u.EmailVerifiedAt IS NULL THEN 0 ELSE 1 END AS BIT) AS EmailVerified
                FROM dbo.Users AS u JOIN dbo.Roles AS r ON r.IDRole = u.IDRole
                WHERE u.IDUser = {id} AND u.IsGuest = 0
                """)
            .ToListAsync(cancellationToken)).SingleOrDefault();

    public async Task<ProfileRow?> FindProfileAsync(int id, CancellationToken cancellationToken) =>
        (await database.Database
            .SqlQuery<ProfileRow>($"""
                SELECT u.IDUser AS Id, r.Name AS RoleName, u.Email, u.FullName, u.Phone, u.IsActive, u.IsGuest, u.TokenVersion,
                    CAST(CASE WHEN u.EmailVerifiedAt IS NULL THEN 0 ELSE 1 END AS BIT) AS EmailVerified
                FROM dbo.Users AS u JOIN dbo.Roles AS r ON r.IDRole = u.IDRole
                WHERE u.IDUser = {id}
                """)
            .ToListAsync(cancellationToken)).SingleOrDefault();

    /// <summary>
    /// Bloqueo progresivo: desde el 5.º intento seguido la cuenta queda bloqueada 1 minuto y la duración se duplica con cada intento más
    /// (2, 4, 8, 16, 32) hasta un tope de 60. Una sola sentencia cuenta y decide: dos intentos simultáneos nunca cuentan como uno, y como
    /// el estado vive en la base de datos funciona igual con varias réplicas.
    /// </summary>
    public Task RecordFailedAttemptAsync(string email, DateTime now, CancellationToken cancellationToken) =>
        database.Database.ExecuteSqlAsync($"""
            UPDATE u
            SET FailedAttempts = a.Attempts,
                LockedUntil = CASE WHEN a.Attempts >= 5 THEN DATEADD(MINUTE, m.LockMinutes, {now}) ELSE u.LockedUntil END
            FROM dbo.Users AS u
            CROSS APPLY (SELECT Attempts = CASE WHEN u.FailedAttempts < 255 THEN u.FailedAttempts + 1 ELSE 255 END) AS a
            CROSS APPLY (SELECT LockMinutes = CASE WHEN a.Attempts < 5 THEN 0
                                                   WHEN a.Attempts - 5 >= 6 THEN 60
                                                   ELSE POWER(2, a.Attempts - 5) END) AS m
            WHERE u.Email = {email} AND u.IsGuest = 0
            """, cancellationToken);

    /// <summary>
    /// Pone a cero los intentos fallidos y abre la sesión: sin esto el contador nunca bajaría y un cliente legítimo acabaría bloqueado por
    /// fallos acumulados durante semanas. Aunque quien llama ya comprobó el bloqueo, aquí se vuelve a comprobar con la fila bloqueada:
    /// defensa ante una carrera entre un intento fallido y uno correcto. Devuelve falso si la cuenta está bloqueada o desactivada.
    /// </summary>
    public async Task<bool> OpenSessionAsync(int userId, IssuedRefreshToken token, DateTime now, CancellationToken cancellationToken)
    {
        var state = (await database.Database
            .SqlQuery<AccountState>($"SELECT IsActive, LockedUntil FROM dbo.Users WITH (UPDLOCK, ROWLOCK) WHERE IDUser = {userId}")
            .ToListAsync(cancellationToken)).SingleOrDefault();
        if (state is null || !state.IsActive || state.LockedUntil > now)
        {
            return false;
        }

        await database.Database.ExecuteSqlAsync($"UPDATE dbo.Users SET FailedAttempts = 0, LockedUntil = NULL WHERE IDUser = {userId}", cancellationToken);
        await SaveTokenAsync(userId, Guid.NewGuid(), token, cancellationToken);
        return true;
    }

    /// <summary>Rota el token: el anterior deja de servir. Reusar uno ya rotado revoca toda su familia, y eso se confirma aunque la respuesta sea un fallo.</summary>
    public async Task<(RotateOutcome Outcome, int UserId)> RotateAsync(string hash, IssuedRefreshToken next, DateTime now, CancellationToken cancellationToken)
    {
        // El bloqueo sobre el token viejo serializa dos refrescos simultáneos con el mismo token: el segundo espera, lo ve ya revocado y lo trata como reutilización
        var current = (await database.Database
            .SqlQuery<StoredRefreshToken>($"""
                SELECT IDRefreshToken AS Id, IDUser AS UserId, IDFamily AS Family, RevokedAt, ExpiresAt
                FROM dbo.RefreshTokens WITH (UPDLOCK, ROWLOCK) WHERE TokenHash = {hash}
                """)
            .ToListAsync(cancellationToken)).SingleOrDefault();
        if (current is null)
        {
            return (RotateOutcome.NotFound, 0);
        }

        if (current.RevokedAt is not null)
        {
            // Un token ya rotado o revocado que vuelve a presentarse indica que fue robado: se invalida toda la familia
            await RevokeFamilyAsync(current.Family, now, cancellationToken);
            // Quien lo robó puede tener también un token de acceso: dejan de valer los que ya salieron
            await database.Database.ExecuteSqlAsync($"UPDATE dbo.Users SET TokenVersion = TokenVersion + 1 WHERE IDUser = {current.UserId}", cancellationToken);
            return (RotateOutcome.ReuseDetected, current.UserId);
        }

        if (current.ExpiresAt <= now)
        {
            return (RotateOutcome.Expired, current.UserId);
        }

        var active = await database.Database
            .SqlQuery<bool>($"SELECT CAST(IsActive AS BIT) AS Value FROM dbo.Users WHERE IDUser = {current.UserId}")
            .ToListAsync(cancellationToken);
        if (active is not [true])
        {
            await RevokeFamilyAsync(current.Family, now, cancellationToken);
            return (RotateOutcome.UserInactive, current.UserId);
        }

        await SaveTokenAsync(current.UserId, current.Family, next, cancellationToken);
        await database.Database.ExecuteSqlAsync($"""
            UPDATE dbo.RefreshTokens
            SET RevokedAt = {now}, IDReplacedBy = (SELECT IDRefreshToken FROM dbo.RefreshTokens WHERE TokenHash = {next.Hash})
            WHERE IDRefreshToken = {current.Id}
            """, cancellationToken);
        return (RotateOutcome.Rotated, current.UserId);
    }

    /// <summary>
    /// Cierra la sesión del token: revoca toda su familia y deja sin efecto los tokens de acceso de la cuenta (las otras sesiones los
    /// renuevan con su refresco). Poseer el token es la prueba de que la sesión es suya. Repetirlo, o cerrarla con
    /// un token desconocido, no es un error: el resultado es el mismo.
    /// </summary>
    public Task RevokeFamilyByTokenAsync(string hash, DateTime now, CancellationToken cancellationToken) =>
        database.Database.ExecuteSqlAsync($"""
            UPDATE dbo.Users SET TokenVersion = TokenVersion + 1
            WHERE IDUser = (SELECT IDUser FROM dbo.RefreshTokens WHERE TokenHash = {hash} AND RevokedAt IS NULL);
            UPDATE dbo.RefreshTokens SET RevokedAt = {now}
            WHERE RevokedAt IS NULL AND IDFamily = (SELECT IDFamily FROM dbo.RefreshTokens WHERE TokenHash = {hash})
            """, cancellationToken);

    /// <summary>Ejecuta el trabajo en una transacción que siempre se confirma, salvo que lance: lo que ya se hizo (revocar una familia) debe conservarse.</summary>
    public Task<T> InTransactionAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken) =>
        database.Database.CreateExecutionStrategy().ExecuteAsync(async token =>
        {
            await using var transaction = await database.Database.BeginTransactionAsync(token);
            var result = await work(token);
            await transaction.CommitAsync(token);
            return result;
        }, cancellationToken);

    /// <summary>
    /// Ejecuta el trabajo en una transacción que se confirma solo si el trabajo lo pide: activar el segundo factor y abrir la sesión se
    /// confirman juntos o ninguno, para que una cuenta bloqueada a mitad de camino no pierda los códigos que nunca vio.
    /// </summary>
    public Task<T> InTransactionUnlessAsync<T>(Func<CancellationToken, Task<(T Value, bool Commit)>> work, CancellationToken cancellationToken) =>
        database.Database.CreateExecutionStrategy().ExecuteAsync(async token =>
        {
            database.ChangeTracker.Clear();
            await using var transaction = await database.Database.BeginTransactionAsync(token);
            var (value, commit) = await work(token);
            if (commit)
            {
                await database.SaveChangesAsync(token);
                await transaction.CommitAsync(token);
            }

            return value;
        }, cancellationToken);

    // Solo se guarda el hash: un volcado de la base de datos no entrega tokens utilizables
    private Task<int> SaveTokenAsync(int userId, Guid family, IssuedRefreshToken token, CancellationToken cancellationToken) =>
        database.Database.ExecuteSqlAsync($"""
            INSERT INTO dbo.RefreshTokens (IDUser, IDFamily, TokenHash, ExpiresAt) VALUES ({userId}, {family}, {token.Hash}, {token.ExpiresAt})
            """, cancellationToken);

    private Task<int> RevokeFamilyAsync(Guid family, DateTime now, CancellationToken cancellationToken) =>
        database.Database.ExecuteSqlAsync($"UPDATE dbo.RefreshTokens SET RevokedAt = {now} WHERE IDFamily = {family} AND RevokedAt IS NULL", cancellationToken);

    private sealed record AccountState(bool IsActive, DateTime? LockedUntil);
}
