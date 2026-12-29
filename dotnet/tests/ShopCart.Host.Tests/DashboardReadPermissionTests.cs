using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// Lo que la cuenta de la aplicación puede leer para los reportes del panel (V0023) y lo que no: el texto libre del cliente, el token
/// del carrito de invitado y el origen de un cambio de estado de un pago. Se prueba como la cuenta de la aplicación, no como el administrador de la base.
/// El motivo de un reembolso sí se lee desde V0062: la lista de reembolsos lo muestra (<c>PaymentReadsTests</c>).
/// El cobro del proveedor se lee desde V0065: la ruta del checkout devuelve el ya creado (<c>CardCheckoutTests</c>).
/// </summary>
[Trait("Category", "Database")]
public sealed class DashboardReadPermissionTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>
{
    [Theory]
    [InlineData("SELECT IDOrderLine, IDOrder, IDVariant, IDCategory, Quantity, ReturnedQuantity, LineTotal FROM dbo.OrderLines")]
    [InlineData("SELECT IDReturn, IDOrder, RefundAmount FROM dbo.Returns")]
    [InlineData("SELECT IDReturn, IDOrderLine, RefundAmount FROM dbo.ReturnLines")]
    [InlineData("SELECT IDCart, IDUser, Status, LastActivityAt FROM dbo.Carts")]
    [InlineData("SELECT IDCart, IDVariant, Quantity FROM dbo.CartItems")]
    [InlineData("SELECT IDPayment, IDPaymentMethod, IDPaymentStatus FROM dbo.Payments")]
    [InlineData("SELECT IDPaymentMethod, Kind FROM dbo.PaymentMethods")]
    [InlineData("SELECT SettingKey, SettingValue FROM dbo.Configuration")]
    public async Task Reads_what_the_reports_use(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldBeNull();

    [Theory]
    [InlineData("SELECT Reason FROM dbo.Returns")]
    [InlineData("SELECT Source FROM dbo.PaymentStatusHistory")]
    [InlineData("SELECT * FROM dbo.Carts")]
    [InlineData("SELECT * FROM dbo.Payments")]
    public async Task Cannot_read_the_free_text_the_tokens_and_the_payment_data(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldNotBeNull().ShouldContain("denied");

    [Theory]
    [InlineData("UPDATE dbo.Configuration SET SettingValue = N'1'")]
    [InlineData("DELETE FROM dbo.Returns")]
    [InlineData("DELETE FROM dbo.Orders")]
    public async Task Cannot_write_any_of_them(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldNotBeNull().ShouldContain("denied");
}
