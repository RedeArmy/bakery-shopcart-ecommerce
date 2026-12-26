using Microsoft.AspNetCore.Http;
using ShopCart.SharedKernel;

namespace ShopCart.Payments.Infrastructure.Cards;

internal enum CardEventKind
{
    Succeeded,
    Failed,
    Other,
}

/// <summary>Un aviso del proveedor ya verificado y traducido: de él no se guarda ningún dato de la persona que pagó.</summary>
/// <param name="Reference">El cobro alojado al que se refiere; el pago se busca por él.</param>
internal sealed record CardEvent(
    string MessageId, string Type, CardEventKind Kind, string? Reference, long? AmountCents, string? Currency, long? FeeCents);

/// <summary>Los proveedores que avisan (ADR-0042): cada uno verifica su firma y traduce su cuerpo a <see cref="CardEvent"/>.</summary>
internal interface ICardWebhook
{
    /// <summary>Falso si el despliegue no tiene el secreto con el que comprobar sus avisos.</summary>
    bool Configured { get; }

    Result<CardEvent> Read(IHeaderDictionary headers, byte[] body, DateTimeOffset now);
}
