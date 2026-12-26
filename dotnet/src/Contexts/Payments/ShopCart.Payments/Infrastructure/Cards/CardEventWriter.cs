using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using ShopCart.Payments.Domain;

namespace ShopCart.Payments.Infrastructure.Cards;

/// <summary>
/// Aplica un aviso verificado: lo anota y hace su efecto en la misma transacción, así que un fallo no deja un aviso dado por atendido.
/// La unicidad de <c>(Provider, MessageId)</c> hace que un reintento del proveedor no haga nada.
/// </summary>
internal sealed class CardEventWriter(PaymentsDbContext database, ReviewWriter payments)
{
    public const string Duplicate = "Duplicate";
    public const string Ignored = "Ignored";
    public const string Failed = "Failed";
    public const string UnknownCheckout = "UnknownCheckout";
    public const string AmountMismatch = "AmountMismatch";

    private const int DuplicateKey = 2627;
    private const int DuplicateIndex = 2601;

    public Task<string> ApplyAsync(string provider, CardEvent received, DateTime now, CancellationToken cancellationToken) =>
        database.Database.CreateExecutionStrategy().ExecuteAsync(async cancel =>
        {
            database.ChangeTracker.Clear();
            await using var transaction = await database.Database.BeginTransactionAsync(cancel);

            // Solo lo que identifica el cobro: el cuerpo del proveedor trae nombre, correo, teléfono y NIT
            var payload = JsonSerializer.Serialize(new
            {
                event_type = received.Type,
                checkout = received.Reference,
                amount_in_cents = received.AmountCents,
                currency = received.Currency,
                fee = received.FeeCents,
            });
            long entry;
            try
            {
                entry = (await database.Database.SqlQuery<long>($"""
                    INSERT INTO dbo.ReceivedWebhooks (Provider, MessageId, EventType, Payload, ReceivedAt)
                    VALUES ({provider}, {received.MessageId}, {received.Type}, {payload}, {now});
                    SELECT CAST(SCOPE_IDENTITY() AS BIGINT) AS Value;
                    """).ToListAsync(cancel))[0];
            }
            catch (SqlException exception) when (exception.Number is DuplicateKey or DuplicateIndex)
            {
                return Duplicate;
            }

            var result = await EffectAsync(provider, received, now, cancel);
            await database.Database.ExecuteSqlAsync($"UPDATE dbo.ReceivedWebhooks SET Result = {result} WHERE IDReceivedWebhook = {entry}", cancel);
            await database.SaveChangesAsync(cancel);
            await transaction.CommitAsync(cancel);
            return result;
        }, cancellationToken);

    private async Task<string> EffectAsync(string provider, CardEvent received, DateTime now, CancellationToken cancellationToken)
    {
        if (received.Kind == CardEventKind.Other)
        {
            return Ignored;
        }

        var paymentId = (await database.Database.SqlQuery<int>(
                $"SELECT IDPayment AS Value FROM dbo.Payments WHERE ExternalReference = {received.Reference} AND Provider = {provider}")
            .ToListAsync(cancellationToken)).Cast<int?>().FirstOrDefault();
        if (paymentId is null)
        {
            return UnknownCheckout;
        }

        // Un intento fallido no cierra el pago: el cliente puede reintentar en la misma página hasta que venza
        if (received.Kind == CardEventKind.Failed)
        {
            return Failed;
        }

        var amount = received.AmountCents!.Value / 100m;
        var fee = received.FeeCents is > 0 ? received.FeeCents.Value / 100m : (decimal?)null;
        return await payments.ConfirmCardAsync(paymentId.Value, received.Currency == "GTQ" ? amount : null, new Confirmation(null, "Webhook", fee), now, cancellationToken)
            ?? AmountMismatch;
    }
}
