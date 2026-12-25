using System.Data;
using Microsoft.Data.SqlClient;
using ShopCart.WebKernel.Authentication;

namespace ShopCart.Host.Infrastructure;

/// <summary>Lee el estado de la cuenta por su clave primaria; una cuenta que no existe no tiene ningún token vigente.</summary>
internal sealed class SqlAccessTokenState(IConfiguration configuration) : IAccessTokenState
{
    public async Task<bool> IsCurrentAsync(int userId, int version)
    {
        await using var connection = new SqlConnection(DatabaseSettings.ConnectionString(configuration));
        await connection.OpenAsync();
        await using var command = new SqlCommand("SELECT 1 FROM dbo.Users WHERE IDUser = @IDUser AND IsActive = 1 AND TokenVersion = @Version", connection);
        command.Parameters.Add("@IDUser", SqlDbType.Int).Value = userId;
        command.Parameters.Add("@Version", SqlDbType.Int).Value = version;
        return await command.ExecuteScalarAsync() is not null;
    }
}
