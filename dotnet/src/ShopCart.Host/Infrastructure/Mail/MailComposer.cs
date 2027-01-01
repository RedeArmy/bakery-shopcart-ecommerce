using System.Globalization;
using Microsoft.Data.SqlClient;
using ShopCart.PersistenceKernel;

namespace ShopCart.Host.Infrastructure.Mail;

/// <summary>Los correos de un aviso: a quién van y qué dicen, con los datos del momento en que se envían.</summary>
internal sealed class MailComposer(MailSettings settings)
{
    // Roles de la semilla S0001: 2 operador, 3 administrador
    private const byte Staff = 2;
    private const byte Administrators = 3;

    private const string Signature = "\n\nLuca's Bakery";

    private static readonly Dictionary<string, string> Statuses = new(StringComparer.Ordinal)
    {
        ["Paid"] = "pagado",
        ["InPreparation"] = "en preparación",
        ["Dispatched"] = "en camino",
        ["Delivered"] = "entregado",
        ["Cancelled"] = "cancelado",
        ["Returned"] = "devuelto",
    };

    public async Task<IReadOnlyList<Mail>> ComposeAsync(SqlConnection connection, string kind, int reference, CancellationToken cancellationToken)
    {
        if (kind == OutboxKinds.BankAccountChanged)
        {
            var administrators = await AddressesAsync(connection, Administrators, cancellationToken);
            return [.. administrators.Select(to => new Mail(to, "Cambió una cuenta bancaria de la tienda",
                $"Se agregó o modificó una cuenta bancaria donde pagan los clientes. Si no fue usted, revísela cuanto antes:\n{settings.ShopUrl}/admin/bank-accounts{Signature}"))];
        }

        var order = await OrderAsync(connection, reference, cancellationToken);
        if (order is null)
        {
            return [];
        }

        var (number, total, status, email, name) = order;
        var track = $"Puede consultar su pedido con su número y su correo en {settings.ShopUrl}/orders";
        Mail Customer(string subject, string text) => new(email, subject, $"Hola, {name}:\n\n{text}\n\n{track}{Signature}");
        switch (kind)
        {
            case OutboxKinds.OrderPlaced:
                var staff = await AddressesAsync(connection, Staff, cancellationToken);
                var mails = staff.Select(to => new Mail(to, $"Pedido nuevo {number}", $"Entró el pedido {number} por Q{total}.\n{settings.ShopUrl}/admin/orders{Signature}")).ToList();
                if (email is not null)
                {
                    mails.Add(Customer($"Recibimos su pedido {number}", $"Recibimos su pedido {number} por Q{total}. Escriba ese número como referencia si paga con depósito."));
                }

                return mails;
            case OutboxKinds.ProofUploaded:
                return [.. (await AddressesAsync(connection, Staff, cancellationToken)).Select(to => new Mail(to,
                    $"Comprobante por revisar: {number}", $"El pedido {number} tiene un comprobante nuevo.\n{settings.ShopUrl}/admin/payments/deposits{Signature}"))];
            case OutboxKinds.PaymentApproved when email is not null:
                return [Customer($"Confirmamos su pago del pedido {number}", $"Confirmamos el pago de Q{total} del pedido {number}.")];
            case OutboxKinds.PaymentRejected when email is not null:
                return [Customer($"No pudimos confirmar su pago del pedido {number}", $"Revisamos el comprobante del pedido {number} y no pudimos confirmarlo. Entre a su pedido para ver el motivo.")];
            case OutboxKinds.OrderCancelled when email is not null:
                return [Customer($"Su pedido {number} se canceló", $"El pedido {number} quedó cancelado.")];
            case OutboxKinds.OrderStatusChanged when email is not null:
                return [Customer($"Su pedido {number} está {Statuses.GetValueOrDefault(status, status)}", $"El pedido {number} ahora está {Statuses.GetValueOrDefault(status, status)}.")];
            default:
                return [];
        }
    }

    private sealed record OrderSummary(string Number, string Total, string Status, string? Email, string Name);

    private static async Task<OrderSummary?> OrderAsync(SqlConnection connection, int order, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(
            """
            SELECT o.OrderNumber, o.Total, s.Name, u.Email, u.FullName
            FROM dbo.Orders AS o
            JOIN dbo.OrderStatuses AS s ON s.IDOrderStatus = o.IDOrderStatus
            JOIN dbo.Users AS u ON u.IDUser = o.IDUser
            WHERE o.IDOrder = @Order
            """, connection);
        command.Parameters.AddWithValue("@Order", order);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var email = await reader.IsDBNullAsync(3, cancellationToken) ? null : reader.GetString(3);
        var name = await reader.IsDBNullAsync(4, cancellationToken) ? string.Empty : reader.GetString(4);
        return new OrderSummary(
            reader.GetString(0), reader.GetDecimal(1).ToString("0.00", CultureInfo.InvariantCulture), reader.GetString(2), email, name);
    }

    private static async Task<List<string>> AddressesAsync(SqlConnection connection, byte fromRole, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(
            "SELECT Email FROM dbo.Users WHERE IDRole BETWEEN @From AND 3 AND IsActive = 1 AND Email IS NOT NULL", connection);
        command.Parameters.AddWithValue("@From", fromRole);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var addresses = new List<string>();
        while (await reader.ReadAsync(cancellationToken))
        {
            addresses.Add(reader.GetString(0));
        }

        return addresses;
    }
}
