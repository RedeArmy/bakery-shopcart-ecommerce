// cspell:ignore ABCDEFGHJKLMNPQRSTUVWXYZ
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using ShopCart.PersistenceKernel;

namespace ShopCart.Identity.Infrastructure;

/// <summary>El segundo factor de una cuenta tal como está: el secreto cifrado, si se confirmó y el último paso aceptado.</summary>
internal sealed record SecondFactorRow(byte[] Secret, DateTime? ConfirmedAt, long? LastStep);

/// <summary>
/// Las sentencias del segundo factor. Comparten el contexto de las sesiones para que activar el factor y abrir la sesión puedan ir en la
/// misma transacción. Cada regla que no debe romperse con dos solicitudes a la vez (usar un código una sola vez, no sobrescribir un factor
/// confirmado) es una sentencia con su condición, no una lectura seguida de una escritura.
/// </summary>
internal sealed class SecondFactorStore(SessionDbContext database)
{
    private const int DuplicateKey = 2627;

    // La bitácora solo admite Create, Update, Deactivate y StatusChange: activar el factor es crear el de la cuenta
    private static readonly AuditSubject Subject = new("Users", "UserSecondFactor");

    // Sin el 0, el 1, la I ni la O: un código de recuperación se copia a mano y esas letras se confunden
    private const string RecoveryAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private const int RecoveryCodeLength = 10;

    public async Task<SecondFactorRow?> FindAsync(int userId, CancellationToken cancellationToken) =>
        (await database.Database
            .SqlQuery<SecondFactorRow>($"SELECT Secret, ConfirmedAt, LastStep FROM dbo.UserSecondFactors WHERE IDUser = {userId}")
            .ToListAsync(cancellationToken)).SingleOrDefault();

    /// <summary>
    /// Guarda un secreto nuevo sin confirmar, y reemplaza el anterior si tampoco se confirmó. Un factor ya confirmado nunca se sobrescribe:
    /// quien solo conoce la contraseña no puede cambiarlo por el suyo. Devuelve falso en ese caso.
    /// </summary>
    public async Task<bool> StartAsync(int userId, byte[] encryptedSecret, DateTime now, CancellationToken cancellationToken)
    {
        var replaced = await database.Database.ExecuteSqlAsync(
            $"UPDATE dbo.UserSecondFactors SET Secret = {encryptedSecret}, CreatedAt = {now} WHERE IDUser = {userId} AND ConfirmedAt IS NULL", cancellationToken);
        if (replaced == 1)
        {
            return true;
        }

        try
        {
            return await database.Database.ExecuteSqlAsync($"""
                INSERT INTO dbo.UserSecondFactors (IDUser, Secret, CreatedAt)
                SELECT {userId}, {encryptedSecret}, {now}
                WHERE NOT EXISTS (SELECT 1 FROM dbo.UserSecondFactors WHERE IDUser = {userId})
                """, cancellationToken) == 1;
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: DuplicateKey })
        {
            // Otra solicitud lo creó entre la comprobación y la inserción: tampoco se sobrescribe
            return false;
        }
        catch (SqlException exception) when (exception.Number == DuplicateKey)
        {
            return false;
        }
    }

    /// <summary>Confirma el factor con el paso del primer código bueno. Falso si ya estaba confirmado o no existe.</summary>
    public async Task<bool> ConfirmAsync(int userId, long step, DateTime now, CancellationToken cancellationToken) =>
        await database.Database.ExecuteSqlAsync(
            $"UPDATE dbo.UserSecondFactors SET ConfirmedAt = {now}, LastStep = {step} WHERE IDUser = {userId} AND ConfirmedAt IS NULL", cancellationToken) == 1;

    /// <summary>
    /// Acepta un paso solo si es posterior al último aceptado: un código se usa una vez, y dos solicitudes con el mismo código a la vez no
    /// pueden ganar las dos, porque lo decide la sentencia.
    /// </summary>
    public async Task<bool> AcceptStepAsync(int userId, long step, CancellationToken cancellationToken) =>
        await database.Database.ExecuteSqlAsync($"""
            UPDATE dbo.UserSecondFactors SET LastStep = {step}
            WHERE IDUser = {userId} AND ConfirmedAt IS NOT NULL AND (LastStep IS NULL OR LastStep < {step})
            """, cancellationToken) == 1;

    /// <summary>Gasta un código de recuperación: falso si no existe, no es de esta cuenta o ya se usó.</summary>
    public async Task<bool> UseRecoveryCodeAsync(int userId, string codeHash, DateTime now, CancellationToken cancellationToken) =>
        await database.Database.ExecuteSqlAsync(
            $"UPDATE dbo.RecoveryCodes SET UsedAt = {now} WHERE IDUser = {userId} AND CodeHash = {codeHash} AND UsedAt IS NULL", cancellationToken) == 1;

    public async Task SaveRecoveryCodesAsync(int userId, IEnumerable<string> hashes, CancellationToken cancellationToken)
    {
        foreach (var hash in hashes)
        {
            await database.Database.ExecuteSqlAsync($"INSERT INTO dbo.RecoveryCodes (IDUser, CodeHash) VALUES ({userId}, {hash})", cancellationToken);
        }
    }

    /// <summary>Anota en la bitácora que la propia cuenta activó su segundo factor; se guarda con la transacción que lo confirma.</summary>
    public void RecordEnrolment(int userId) =>
        database.Record(userId, Subject, userId, "Create", previous: null, new { Confirmed = true });

    /// <summary>Códigos de diez caracteres con 32 letras y cifras posibles cada uno (50 bits), escritos en dos grupos de cinco.</summary>
    public static IReadOnlyList<string> NewRecoveryCodes(int count)
    {
        var codes = new List<string>(count);
        for (var index = 0; index < count; index++)
        {
            var characters = new char[RecoveryCodeLength];
            for (var position = 0; position < characters.Length; position++)
            {
                characters[position] = RecoveryAlphabet[RandomNumberGenerator.GetInt32(RecoveryAlphabet.Length)];
            }

            codes.Add($"{new string(characters, 0, 5)}-{new string(characters, 5, 5)}");
        }

        return codes;
    }

    /// <summary>Lo que se compara de un código escrito por una persona: sin espacios ni guiones y en mayúsculas.</summary>
    public static string Normalise(string code) =>
        new(code.Where(char.IsAsciiLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    public static bool LooksLikeRecoveryCode(string normalised) => normalised.Length == RecoveryCodeLength && normalised.All(RecoveryAlphabet.Contains);
}
