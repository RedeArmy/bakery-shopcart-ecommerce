// Datos de una pastelería guatemalteca, en español: no se revisan con el diccionario
// cspell:disable
using System.Globalization;
using System.Text;

namespace ShopCart.Host.Tests;

/// <summary>
/// Las ventas, devoluciones, pagos y carritos de los reportes del panel. Cada pedido cae en un día distinto de Guatemala (UTC-6) con la
/// intención de probar un borde: el último milisegundo de un día, la medianoche siguiente, un pedido cancelado, uno sin pagar, uno devuelto
/// por completo, el empate de un promedio que se redondea a mitad-par. Cada fila lleva el prefijo <c>DT-</c> y se borra al terminar, porque otras
/// pruebas vacían el catálogo y las tablas que lo referencian no se lo permitirían.
/// </summary>
internal sealed class DashboardData(ShopCartDatabaseFixture database)
{
    /// <summary>El instante de «ahora» de las pruebas: las 12:00 del 31 de marzo en Guatemala.</summary>
    public static readonly DateTimeOffset Now = new(2026, 3, 31, 18, 0, 0, TimeSpan.Zero);

    public const string NowText = "2026-03-31T18:00:00";

    private sealed record Line(string Sku, int Quantity, decimal Unit, string Category = "pasteles", int Returned = 0, decimal Refund = 0m);

    public async Task ResetAsync()
    {
        await CleanAsync();
        await database.ExecuteAsync(Script());
    }

    public async Task CleanAsync() => await database.ExecuteAsync("""
        DECLARE @orders TABLE (IDOrder INT PRIMARY KEY);
        INSERT @orders SELECT IDOrder FROM dbo.Orders WHERE OrderNumber LIKE N'DT-%';
        DELETE FROM dbo.ReturnLines WHERE IDReturn IN (SELECT IDReturn FROM dbo.Returns WHERE IDOrder IN (SELECT IDOrder FROM @orders));
        DELETE FROM dbo.Returns WHERE IDOrder IN (SELECT IDOrder FROM @orders);
        DELETE FROM dbo.Payments WHERE IDOrder IN (SELECT IDOrder FROM @orders);
        DELETE FROM dbo.OrderLines WHERE IDOrder IN (SELECT IDOrder FROM @orders);
        DELETE FROM dbo.Orders WHERE IDOrder IN (SELECT IDOrder FROM @orders);
        DELETE FROM dbo.CartItems WHERE IDCart IN (SELECT IDCart FROM dbo.Carts WHERE IDUser IN (SELECT IDUser FROM dbo.Users WHERE Email LIKE N'%@dashboard.test') OR GuestToken LIKE '00000000-0000-0000-0000-0000000000d%');
        DELETE FROM dbo.Carts WHERE IDUser IN (SELECT IDUser FROM dbo.Users WHERE Email LIKE N'%@dashboard.test') OR GuestToken LIKE '00000000-0000-0000-0000-0000000000d%';
        DELETE FROM dbo.Variants WHERE SKU LIKE N'DT-%';
        DELETE FROM dbo.Products WHERE Name LIKE N'DT %';
        DELETE FROM dbo.Categories WHERE Name LIKE N'DT %';
        DELETE FROM dbo.Users WHERE Email LIKE N'%@dashboard.test';
        """);

    private static string Script()
    {
        var script = new StringBuilder("""
            DECLARE @pasteles INT, @galletas INT, @product INT, @user INT, @user2 INT, @user3 INT, @order INT, @return INT, @cart INT;
            INSERT dbo.Categories (Name, IsActive) VALUES (N'DT Pasteles', 1); SET @pasteles = SCOPE_IDENTITY();
            INSERT dbo.Categories (Name, IsActive) VALUES (N'DT Galletas', 1); SET @galletas = SCOPE_IDENTITY();

            INSERT dbo.Products (IDCategory, Name, IsActive) VALUES (@pasteles, N'DT Pastel de chocolate', 1); SET @product = SCOPE_IDENTITY();
            INSERT dbo.Variants (IDProduct, SKU, Price, OnHandStock, IsActive) VALUES (@product, N'DT-PC', 100.00, 50, 1), (@product, N'DT-PG', 50.00, 50, 1);
            INSERT dbo.Products (IDCategory, Name, IsActive) VALUES (@galletas, N'DT Galleta de avena', 1); SET @product = SCOPE_IDENTITY();
            INSERT dbo.Variants (IDProduct, SKU, Price, OnHandStock, IsActive) VALUES (@product, N'DT-GA', 3.50, 500, 1);
            INSERT dbo.Products (IDCategory, Name, IsActive) VALUES (@galletas, N'DT Brownie', 1); SET @product = SCOPE_IDENTITY();
            INSERT dbo.Variants (IDProduct, SKU, Price, OnHandStock, IsActive) VALUES (@product, N'DT-BR', 7.00, 50, 1);
            INSERT dbo.Products (IDCategory, Name, IsActive) VALUES (@pasteles, N'DT Pastel devuelto', 1); SET @product = SCOPE_IDENTITY();
            INSERT dbo.Variants (IDProduct, SKU, Price, OnHandStock, IsActive) VALUES (@product, N'DT-DV', 7.00, 50, 1);

            INSERT dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (1, N'ana@dashboard.test', N'x', N'Ana Pérez'); SET @user = SCOPE_IDENTITY();
            INSERT dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (1, N'luis@dashboard.test', N'x', N'Luis Gómez'); SET @user2 = SCOPE_IDENTITY();
            INSERT dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (1, N'eva@dashboard.test', N'x', N'Eva Ruiz'); SET @user3 = SCOPE_IDENTITY();

            """);

        // El último milisegundo de un día de Guatemala (05:59:59.999 UTC) y el primero del siguiente (06:00:00 UTC)
        script.Append(Order("DT-01", 5, "2026-03-02T05:59:59.999", new Line("DT-PC", 1, 100.00m)));
        // El producto del pastel pequeño se vendió con la categoría de galletas: la categoría de la línea es la que cuenta
        script.Append(Order("DT-02", 2, "2026-03-02T06:00:00", new Line("DT-PC", 2, 100.00m), new Line("DT-PG", 1, 50.00m, "galletas"), new Line("DT-GA", 3, 3.50m, "galletas")));
        script.Append(Order("DT-03", 6, "2026-03-10T12:00:00", new Line("DT-PC", 1, 100.00m)));
        script.Append(Order("DT-04", 1, null, new Line("DT-GA", 2, 3.50m, "galletas")));
        script.Append(Order("DT-05", 7, "2026-03-15T20:00:00", new Line("DT-PC", 2, 100.00m, Returned: 1, Refund: 100.00m), new Line("DT-GA", 4, 3.50m, "galletas")));
        script.Append(Order("DT-06", 8, "2026-03-20T15:30:00", new Line("DT-DV", 2, 7.00m, Returned: 2, Refund: 14.00m)));
        // Dos pedidos de un mismo día: 10.01 y 10.00 netos son 20.01 entre dos, 10.005, que a mitad-par es 10.00
        script.Append(Order("DT-07", 5, "2026-03-25T16:00:00", new Line("DT-GA", 1, 10.01m, "galletas")));
        script.Append(Order("DT-08", 5, "2026-03-25T18:00:00", new Line("DT-GA", 1, 10.00m, "galletas")));
        script.Append(Order("DT-09", 5, "2026-03-31T05:59:59.999", new Line("DT-PC", 1, 100.00m)));
        script.Append(Order("DT-10", 5, "2026-04-01T05:59:59.999", new Line("DT-GA", 1, 3.50m, "galletas")));
        script.Append(Order("DT-11", 5, "2026-04-01T06:00:00", new Line("DT-GA", 1, 3.50m, "galletas")));
        script.Append(Order("DT-12", 5, "2026-02-27T12:00:00", new Line("DT-PC", 1, 100.00m)));
        script.Append(Order("DT-13", 2, "2026-03-09T07:00:00", new Line("DT-PG", 1, 50.00m)));

        // Dos pagos: un depósito en revisión cuenta, el mismo estado en una tarjeta no
        script.Append("""

            SET @order = (SELECT IDOrder FROM dbo.Orders WHERE OrderNumber = N'DT-04');
            INSERT dbo.Payments (IDOrder, IDPaymentMethod, IDPaymentStatus, Amount, IdempotencyKey, ExpiresAt) VALUES (@order, 2, 2, 7.00, N'DT-pay-1', '2030-01-01');
            SET @order = (SELECT IDOrder FROM dbo.Orders WHERE OrderNumber = N'DT-13');
            INSERT dbo.Payments (IDOrder, IDPaymentMethod, IDPaymentStatus, Amount, IdempotencyKey, ExpiresAt) VALUES (@order, 1, 2, 50.00, N'DT-pay-2', '2030-01-01');
            SET @order = (SELECT IDOrder FROM dbo.Orders WHERE OrderNumber = N'DT-02');
            INSERT dbo.Payments (IDOrder, IDPaymentMethod, IDPaymentStatus, Amount, IdempotencyKey, ExpiresAt) VALUES (@order, 2, 3, 260.50, N'DT-pay-3', '2030-01-01');

            """);

        // Con 24 horas de umbral, el límite es el 30 de marzo a las 18:00: una actividad justo en él ya está abandonada
        script.Append(Cart("00000000-0000-0000-0000-0000000000d1", "@user", "2026-03-30T18:00:00", [("DT-PC", 2)]));
        script.Append(Cart("00000000-0000-0000-0000-0000000000d2", null, "2026-03-29T10:30:00", [("DT-PG", 1), ("DT-GA", 4)]));
        script.Append(Cart("00000000-0000-0000-0000-0000000000d3", "@user2", "2026-03-30T18:00:00.001", [("DT-PC", 1)]));
        script.Append(Cart("00000000-0000-0000-0000-0000000000d4", "@user", "2026-03-01T00:00:00", [("DT-PC", 1)], "Converted"));
        script.Append(Cart("00000000-0000-0000-0000-0000000000d5", null, "2026-03-01T00:00:00", []));
        script.Append(Cart("00000000-0000-0000-0000-0000000000d6", "@user3", "2026-03-01T00:00:00", [("DT-PC", 1)]));
        script.Append(Cart("00000000-0000-0000-0000-0000000000d7", null, "2026-03-01T00:00:00", [("DT-PC", 1)]));
        // Pasan 24 horas y un milisegundo desde su última actividad, pero cruzan 25 cambios de hora del reloj
        script.Append(Cart("00000000-0000-0000-0000-0000000000d8", null, "2026-03-30T17:59:59.999", [("DT-GA", 1)]));
        return script.ToString();
    }

    private static string Order(string number, int status, string? paidAt, params Line[] lines)
    {
        var subtotal = lines.Sum(line => (line.Quantity * line.Unit));
        var refund = lines.Sum(line => line.Refund);
        var sql = new StringBuilder();
        sql.Append(CultureInfo.InvariantCulture, $"""

            INSERT dbo.Orders (OrderNumber, IDUser, IDOrderStatus, DeliveryRecipient, DeliveryPhone, DeliveryLine1, DeliveryMunicipality, DeliveryDepartment,
                               RequestedDeliveryDate, Subtotal, Discount, Shipping, Total, TaxableBase, Vat, CreatedAt, PaidAt)
            VALUES (N'{number}', @user, {status}, N'Ana Pérez', N'55555555', N'6a avenida', N'Guatemala', N'Guatemala',
                    '2026-05-01', {subtotal}, 0, 0, {subtotal}, {subtotal}, 0, '2026-02-01', {(paidAt is null ? "NULL" : $"'{paidAt}'")});
            SET @order = SCOPE_IDENTITY();

            """);
        foreach (var line in lines)
        {
            var category = line.Category == "pasteles" ? "@pasteles" : "@galletas";
            sql.Append(CultureInfo.InvariantCulture, $"""
                INSERT dbo.OrderLines (IDOrder, IDVariant, IDCategory, SKU, ProductName, Attributes, Quantity, UnitPrice, LineDiscount, LineTotal, ReturnedQuantity)
                SELECT @order, IDVariant, {category}, SKU, N'Producto', N'', {line.Quantity}, {line.Unit}, 0, {line.Quantity * line.Unit}, {line.Returned}
                FROM dbo.Variants WHERE SKU = N'{line.Sku}';

                """);
        }

        if (refund > 0)
        {
            sql.Append(CultureInfo.InvariantCulture, $"""
                INSERT dbo.Returns (IDOrder, Type, Reason, RefundAmount, IDUser) VALUES (@order, N'{(status == 8 ? "Full" : "Partial")}', N'Prueba', {refund}, @user);
                SET @return = SCOPE_IDENTITY();

                """);
            foreach (var line in lines.Where(line => line.Refund > 0))
            {
                sql.Append(CultureInfo.InvariantCulture, $"""
                    INSERT dbo.ReturnLines (IDReturn, IDOrderLine, Quantity, RefundAmount)
                    SELECT @return, IDOrderLine, {line.Returned}, {line.Refund} FROM dbo.OrderLines WHERE IDOrder = @order AND SKU = N'{line.Sku}';

                    """);
            }
        }

        return sql.ToString();
    }

    private static string Cart(string guest, string? user, string lastActivity, (string Sku, int Quantity)[] items, string status = "Active")
    {
        var sql = new StringBuilder();
        sql.Append(CultureInfo.InvariantCulture, $"""

            INSERT dbo.Carts (IDUser, GuestToken, Status, CreatedAt, LastActivityAt) VALUES ({user ?? "NULL"}, '{guest}', N'{status}', '2026-01-01', '{lastActivity}');
            SET @cart = SCOPE_IDENTITY();

            """);
        foreach (var (sku, quantity) in items)
        {
            sql.Append(CultureInfo.InvariantCulture, $"INSERT dbo.CartItems (IDCart, IDVariant, Quantity) SELECT @cart, IDVariant, {quantity} FROM dbo.Variants WHERE SKU = N'{sku}';\n");
        }

        return sql.ToString();
    }
}
