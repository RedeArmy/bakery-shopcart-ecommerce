using ShopCart.Identity.Domain;
using ShopCart.Identity.Infrastructure;
using ShopCart.SharedKernel;

namespace ShopCart.Identity.Features.PersonalData;

/// <summary>openapi.yaml, <c>PersonalData</c>.</summary>
public sealed record PersonalDataResponse(
    PersonalProfile Profile, IReadOnlyList<PersonalAddress> Addresses, IReadOnlyList<PersonalOrder> Orders);

public sealed record PersonalProfile(string Email, string FullName, string? Phone, string CreatedAt);

public sealed record PersonalAddress(
    string Label, string Recipient, string Phone, string Line1, string? Line2, string Municipality, string Department, string? Reference);

public sealed record PersonalOrder(
    string OrderNumber, string Status, string CreatedAt, string Total, string FulfilmentType, string? DeliveryRecipient,
    string? DeliveryPhone, string? DeliveryLine1, string? DeliveryMunicipality, string? DeliveryDepartment, string? DeliveryNotes,
    IReadOnlyList<PersonalOrderLine> Lines);

public sealed record PersonalOrderLine(
    string ProductName, string Attributes, int Quantity, string UnitPrice, string LineTotal, string? Inscription);

/// <summary>La copia de los datos propios y el borrado de la cuenta (TD-49).</summary>
internal sealed class PersonalDataService(
    SessionStore sessions, PersonalDataStore data, HashingGate hashing, IClock clock)
{
    public static readonly DomainError OpenBusiness = new(
        "ACCOUNT_HAS_OPEN_ORDERS", "The account has an order or a refund still open; it can be erased when they are finished.");

    public async Task<PersonalDataResponse?> ExportAsync(int userId, CancellationToken cancellationToken)
    {
        if (await data.ProfileAsync(userId, cancellationToken) is not { } profile)
        {
            return null;
        }

        var addresses = await data.AddressesAsync(userId, cancellationToken);
        var orders = await data.OrdersAsync(userId, cancellationToken);
        var lines = (await data.LinesAsync(userId, cancellationToken)).ToLookup(line => line.IdOrder);
        return new PersonalDataResponse(
            new PersonalProfile(profile.Email, profile.FullName, profile.Phone, WebKernel.ApiDates.Instant(profile.CreatedAt)),
            [.. addresses.Select(row => new PersonalAddress(
                row.Label, row.Recipient, row.Phone, row.Line1, row.Line2, row.Municipality, row.Department, row.Reference))],
            [.. orders.OrderBy(order => order.IdOrder).Select(order => new PersonalOrder(
                order.OrderNumber, order.Status, WebKernel.ApiDates.Instant(order.CreatedAt), Money(order.Total), order.FulfilmentType,
                order.DeliveryRecipient, order.DeliveryPhone, order.DeliveryLine1, order.DeliveryMunicipality, order.DeliveryDepartment,
                order.DeliveryNotes,
                [.. lines[order.IdOrder].Select(line => new PersonalOrderLine(
                    line.ProductName, line.Attributes, line.Quantity, Money(line.UnitPrice), Money(line.LineTotal), line.Inscription))]))]);
    }

    /// <summary>Borra la cuenta de quien ya entró, confirmado con su contraseña; nulo si se hizo.</summary>
    public async Task<DomainError?> EraseAsync(int userId, string password, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow.UtcDateTime;
        var account = await sessions.FindCredentialsByIdAsync(userId, cancellationToken);
        if (account is null)
        {
            return SignInRules.ProfileNotFound;
        }

        if (account.LockedUntil > now)
        {
            return SignInRules.AccountLocked(WebKernel.ApiDates.Instant(account.LockedUntil.Value));
        }

        // Los fallos cuentan para el mismo bloqueo que el inicio de sesión, como al cambiar la contraseña
        if (!await hashing.RunAsync(() => Argon2idPasswordHasher.VerifyAsync(account.PasswordHash, password), cancellationToken))
        {
            await sessions.RecordFailedAttemptAsync(account.Email, now, cancellationToken);
            return AccountRecoveryRules.WrongPassword;
        }

        var erased = await sessions.InTransactionUnlessAsync(async cancel =>
        {
            if (await data.HasOpenBusinessAsync(userId, cancel))
            {
                return (false, false);
            }

            await data.EraseAsync(userId, now, cancel);
            return (true, true);
        }, cancellationToken);
        return erased ? null : OpenBusiness;
    }

    private static string Money(decimal value) => value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
}
