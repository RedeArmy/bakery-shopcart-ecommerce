using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>Las escrituras del cliente sobre su depósito: el intento, la subida del comprobante y sus descargas.</summary>
[Trait("Category", "Database")]
public sealed class PaymentWritesTests(ShopCartDatabaseFixture database, S3Server storage)
    : IClassFixture<ShopCartDatabaseFixture>, IClassFixture<S3Server>, IAsyncLifetime
{
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 3, 2, 9, 5, 0, TimeSpan.Zero));

    // cspell:disable
    private const string Cleanup = """
        DECLARE @users TABLE (IDUser INT PRIMARY KEY);
        INSERT @users SELECT IDUser FROM dbo.Users WHERE Email LIKE N'%@depositos.test';
        DECLARE @orders TABLE (IDOrder INT PRIMARY KEY);
        INSERT @orders SELECT IDOrder FROM dbo.Orders WHERE IDUser IN (SELECT IDUser FROM @users);
        DECLARE @payments TABLE (IDPayment INT PRIMARY KEY);
        INSERT @payments SELECT IDPayment FROM dbo.Payments WHERE IDOrder IN (SELECT IDOrder FROM @orders);
        DELETE FROM dbo.PaymentProofs WHERE IDPayment IN (SELECT IDPayment FROM @payments);
        DISABLE TRIGGER dbo.TR_PaymentStatusHistory_Immutable ON dbo.PaymentStatusHistory;
        DELETE FROM dbo.PaymentStatusHistory WHERE IDPayment IN (SELECT IDPayment FROM @payments);
        ENABLE TRIGGER dbo.TR_PaymentStatusHistory_Immutable ON dbo.PaymentStatusHistory;
        DELETE FROM dbo.PaymentDeposits WHERE IDPayment IN (SELECT IDPayment FROM @payments);
        DELETE FROM dbo.Payments WHERE IDPayment IN (SELECT IDPayment FROM @payments);
        DELETE FROM dbo.Reservations WHERE IDUser IN (SELECT IDUser FROM @users);
        DELETE FROM dbo.Carts WHERE IDUser IN (SELECT IDUser FROM @users);
        DELETE FROM dbo.Orders WHERE IDOrder IN (SELECT IDOrder FROM @orders);
        DELETE FROM dbo.Users WHERE IDUser IN (SELECT IDUser FROM @users);
        DELETE FROM dbo.PaymentMethods WHERE Code = N'DEPOSITOS_PRUEBA';
        DELETE FROM dbo.BankAccounts WHERE HolderName = N'Depositos de prueba';
        DROP TRIGGER IF EXISTS dbo.TR_Prueba_FalloAlRegistrar;
        """;

    // Solo la prueba del almacén S3 usa otro Host que el compartido
    private WebApplicationFactory<Program>? _host;

    private int _customer;
    private int _other;
    private int _operator;
    private int _order;
    private int _payment;
    private int _second;
    private int _secondPayment;
    private int _account;
    private int _otherAccount;
    private int _closedAccount;

    public async ValueTask InitializeAsync()
    {
        await database.ExecuteAsync(Cleanup);
        await database.ExecuteAsync("""
            INSERT dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES
              (1, N'cliente@depositos.test', N'x', N'Cliente deposito'), (1, N'otro@depositos.test', N'x', N'Otra persona'),
              (2, N'operador@depositos.test', N'x', N'Operador deposito');
            DECLARE @customer INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'cliente@depositos.test');
            INSERT dbo.Orders (OrderNumber, IDUser, IDOrderStatus, DeliveryRecipient, DeliveryPhone, DeliveryLine1, DeliveryMunicipality, DeliveryDepartment,
                               RequestedDeliveryDate, Subtotal, Discount, Shipping, Total, TaxableBase, Vat, CreatedAt)
            SELECT number, @customer, 1, N'Ana', N'55555555', N'6a avenida', N'Guatemala', N'Guatemala', '2026-05-01', 200.00, 0, 0, 200.00, 200.00, 0, '2026-03-01T10:00:00'
            FROM (VALUES (N'DEP-0001'), (N'DEP-0002')) AS o(number);
            INSERT dbo.Payments (IDOrder, IDPaymentMethod, IDPaymentStatus, Amount, IdempotencyKey, ExpiresAt, CreatedAt)
            SELECT IDOrder, 2, 1, Total, CONCAT(N'DEP-pay-', IDOrder), '2030-01-01', '2026-03-01T10:00:00' FROM dbo.Orders WHERE IDUser = @customer;
            INSERT dbo.PaymentDeposits (IDPayment)
            SELECT p.IDPayment FROM dbo.Payments AS p JOIN dbo.Orders AS o ON o.IDOrder = p.IDOrder WHERE o.IDUser = @customer;
            INSERT dbo.Carts (IDUser, Status) SELECT @customer, N'Converted' FROM dbo.Orders WHERE IDUser = @customer;
            INSERT dbo.Reservations (IDCart, IDUser, IDOrder, Status, ExpiresAt)
            SELECT (SELECT MIN(IDCart) FROM dbo.Carts WHERE IDUser = @customer), @customer, IDOrder, N'Active', '2030-01-01' FROM dbo.Orders WHERE IDUser = @customer;
            """);

        await database.ExecuteAsync("""
            INSERT dbo.BankAccounts (BankName, AccountType, AccountNumber, HolderName, IsActive)
            VALUES (N'Banco Uno', N'Checking', N'DEP-CTA-1', N'Depositos de prueba', 1), (N'Banco Dos', N'Savings', N'DEP-CTA-2', N'Depositos de prueba', 1),
                   (N'Banco Tres', N'Savings', N'DEP-CTA-3', N'Depositos de prueba', 0);
            """);
        _account = await NumberAsync("SELECT IDBankAccount FROM dbo.BankAccounts WHERE AccountNumber = N'DEP-CTA-1'");
        _otherAccount = await NumberAsync("SELECT IDBankAccount FROM dbo.BankAccounts WHERE AccountNumber = N'DEP-CTA-2'");
        _closedAccount = await NumberAsync("SELECT IDBankAccount FROM dbo.BankAccounts WHERE AccountNumber = N'DEP-CTA-3'");

        _customer = await NumberAsync("SELECT IDUser FROM dbo.Users WHERE Email = N'cliente@depositos.test'");
        _other = await NumberAsync("SELECT IDUser FROM dbo.Users WHERE Email = N'otro@depositos.test'");
        _operator = await NumberAsync("SELECT IDUser FROM dbo.Users WHERE Email = N'operador@depositos.test'");
        _order = await NumberAsync("SELECT IDOrder FROM dbo.Orders WHERE OrderNumber = N'DEP-0001'");
        _second = await NumberAsync("SELECT IDOrder FROM dbo.Orders WHERE OrderNumber = N'DEP-0002'");
        _payment = await NumberAsync($"SELECT IDPayment FROM dbo.Payments WHERE IDOrder = {_order}");
        _secondPayment = await NumberAsync($"SELECT IDPayment FROM dbo.Payments WHERE IDOrder = {_second}");
    }

    public async ValueTask DisposeAsync() => await database.ExecuteAsync(Cleanup);

    [Fact]
    public async Task Stores_the_proof_under_an_opaque_key_and_puts_the_payment_under_review()
    {
        var content = Png();

        var reply = await UploadAsync(_order, content, "DEP-REF-1", name: @"..\..\recibo ñ.png");

        reply.Status.ShouldBe(HttpStatusCode.Created);
        OpenApiContract.Load().Check("POST", $"/api/v1/orders/{_order}/payment/proofs", 201, reply.Body).ShouldBeEmpty();
        reply.Body!["idPayment"]!.GetValue<int>().ShouldBe(_payment);
        var row = (await database.QueryAsync($"""
            SELECT pr.StorageKey, pr.OriginalFileName, pr.MimeType, pr.SizeBytes, p.IDPaymentStatus, d.ReferenceNumber, d.DepositedAmount,
                   Changes = (SELECT COUNT(*) FROM dbo.PaymentStatusHistory AS h WHERE h.IDPayment = p.IDPayment AND h.IDNewStatus = 2),
                   Audited = (SELECT COUNT(*) FROM dbo.AuditLog AS a WHERE a.EntityName = N'PaymentProof' AND a.EntityKey = CAST(p.IDPayment AS NVARCHAR(40)) AND a.IDUser = {_customer})
            FROM dbo.PaymentProofs AS pr JOIN dbo.Payments AS p ON p.IDPayment = pr.IDPayment JOIN dbo.PaymentDeposits AS d ON d.IDPayment = p.IDPayment
            WHERE pr.IDPaymentProof = {reply.Body["idPaymentProof"]!.GetValue<int>()}
            """))[0];
        row["OriginalFileName"].ShouldBe("recibo _.png");
        row["MimeType"].ShouldBe("image/png");
        row["SizeBytes"].ShouldBe(content.Length);
        row["IDPaymentStatus"].ShouldBe((byte)2);
        row["ReferenceNumber"].ShouldBe("DEP-REF-1");
        row["DepositedAmount"].ShouldBe(200.00m);
        row["Changes"].ShouldBe(1);
        row["Audited"].ShouldBe(1);
        (await File.ReadAllBytesAsync(Stored((string)row["StorageKey"]!), TestContext.Current.CancellationToken)).ShouldBe(content);
    }

    [Fact]
    public async Task Records_the_account_that_received_the_deposit_and_tells_the_reviewer()
    {
        var reply = await UploadAsync(_order, Png(), "DEP-REF-CTA", account: _otherAccount.ToString(CultureInfo.InvariantCulture));

        reply.Status.ShouldBe(HttpStatusCode.Created);
        (await NumberAsync($"SELECT IDBankAccount FROM dbo.PaymentDeposits WHERE IDPayment = {_payment}")).ShouldBe(_otherAccount);
        var queue = await ApiClient.GetAsync(database, "/api/v1/admin/payments/deposits?search=DEP-0001", Token(_operator, "Operator"), Clock);
        var item = queue.Body!["items"]!.AsArray().Single()!;
        item["bankName"]!.GetValue<string>().ShouldBe("Banco Dos");
        item["accountNumber"]!.GetValue<string>().ShouldBe("DEP-CTA-2");
    }

    [Fact]
    public async Task The_same_slip_number_serves_two_accounts_but_not_one_twice()
    {
        (await UploadAsync(_order, Png(), "DEP-REF-DOS")).Status.ShouldBe(HttpStatusCode.Created);

        var same = await UploadAsync(_second, Png(), "DEP-REF-DOS");
        var different = await UploadAsync(_second, Png(), "DEP-REF-DOS", account: _otherAccount.ToString(CultureInfo.InvariantCulture));

        Code(same).ShouldBe("REFERENCE_ALREADY_USED");
        different.Status.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task A_slip_stored_without_account_still_blocks_its_number()
    {
        await database.ExecuteAsync($"UPDATE dbo.PaymentDeposits SET ReferenceNumber = N'DEP-REF-VIEJA' WHERE IDPayment = {_payment}");

        var reply = await UploadAsync(_second, Png(), "DEP-REF-VIEJA");

        Code(reply).ShouldBe("REFERENCE_ALREADY_USED");
    }

    [Theory]
    [InlineData("", HttpStatusCode.UnprocessableEntity, "BANK_ACCOUNT_REQUIRED")]
    [InlineData("999999", HttpStatusCode.NotFound, "NOT_FOUND")]
    [InlineData("abc", HttpStatusCode.BadRequest, "VALIDATION_ERROR")]
    [InlineData("0", HttpStatusCode.BadRequest, "VALIDATION_ERROR")]
    public async Task Refuses_a_proof_without_a_usable_account(string account, HttpStatusCode status, string code)
    {
        var reply = await UploadAsync(_order, Png(), "DEP-REF-1", account: account);

        reply.Status.ShouldBe(status);
        Code(reply).ShouldBe(code);
    }

    [Fact]
    public async Task A_removed_account_counts_only_for_the_attempt_that_already_had_it()
    {
        var closed = _closedAccount.ToString(CultureInfo.InvariantCulture);
        Code(await UploadAsync(_order, Png(), "DEP-REF-1", account: closed)).ShouldBe("NOT_FOUND");
        await database.ExecuteAsync($"UPDATE dbo.PaymentDeposits SET IDBankAccount = {_closedAccount} WHERE IDPayment = {_payment}");

        var reply = await UploadAsync(_order, Png(), "DEP-REF-1", account: "");

        reply.Status.ShouldBe(HttpStatusCode.Created);
    }

    // El pedido es del 1 de marzo y «hoy» es el 2, en hora de Guatemala
    [Theory]
    [InlineData("2026-02-28")]
    [InlineData("2026-03-03")]
    public async Task Refuses_a_deposit_dated_outside_the_life_of_the_order(string date)
    {
        var reply = await UploadAsync(_order, Png(), "DEP-REF-1", date: date);

        reply.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        Code(reply).ShouldBe("DEPOSIT_DATE_INVALID");
    }

    [Fact]
    public async Task Accepts_a_deposit_dated_today()
    {
        var reply = await UploadAsync(_order, Png(), "DEP-REF-1", date: "2026-03-02");

        reply.Status.ShouldBe(HttpStatusCode.Created);
    }

    [Theory]
    [InlineData("MZ not an image", HttpStatusCode.UnsupportedMediaType, "UNSUPPORTED_FILE_TYPE")]
    [InlineData("", HttpStatusCode.UnsupportedMediaType, "UNSUPPORTED_FILE_TYPE")]
    public async Task Refuses_a_file_that_is_not_an_image_or_a_pdf(string content, HttpStatusCode status, string code)
    {
        var reply = await UploadAsync(_order, Encoding.ASCII.GetBytes(content), "DEP-REF-1");

        reply.Status.ShouldBe(status);
        Code(reply).ShouldBe(code);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(200 * 1024)]
    public async Task Refuses_a_file_above_the_limit(int excess)
    {
        var content = new byte[(5 * 1024 * 1024) + excess];
        Png().CopyTo(content, 0);

        var reply = await UploadAsync(_order, content, "DEP-REF-1");

        reply.Status.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
        Code(reply).ShouldBe("PAYLOAD_TOO_LARGE");
    }

    [Theory]
    [InlineData("", "2026-03-01", "200.00")]
    [InlineData("DEP-REF-1", "01/03/2026", "200.00")]
    [InlineData("DEP-REF-1", "2026-03-01", "200")]
    public async Task Refuses_incomplete_data_of_the_deposit(string reference, string date, string amount)
    {
        var reply = await UploadAsync(_order, Png(), reference, date: date, amount: amount);

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        Code(reply).ShouldBe("VALIDATION_ERROR");
    }

    [Fact]
    public async Task Refuses_the_proof_of_another_customer_a_used_reference_and_a_used_file_without_leaving_files()
    {
        var content = Png();
        (await UploadAsync(_order, content, "DEP-REF-1", user: _other)).Status.ShouldBe(HttpStatusCode.NotFound);
        (await UploadAsync(_order, content, "DEP-REF-1")).Status.ShouldBe(HttpStatusCode.Created);
        var before = Directory.GetFiles(database.ProofsDirectory).Length;

        var again = await UploadAsync(_order, Png(), "DEP-REF-9");
        var reference = await UploadAsync(_second, Png(), "DEP-REF-1");
        var file = await UploadAsync(_second, content, "DEP-REF-2");

        Code(again).ShouldBe("NO_PENDING_DEPOSIT");
        reference.Status.ShouldBe(HttpStatusCode.Conflict);
        Code(reference).ShouldBe("REFERENCE_ALREADY_USED");
        file.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        Code(file).ShouldBe("PAYMENT_PROOF_REUSED");
        Directory.GetFiles(database.ProofsDirectory).Length.ShouldBe(before);
    }

    // Un pago que no es de depósito no tiene comprobante que subir
    [Fact]
    public async Task Refuses_a_proof_for_a_card_payment()
    {
        await database.ExecuteAsync($"""
            IF NOT EXISTS (SELECT 1 FROM dbo.PaymentMethods WHERE IDPaymentMethod = 201)
                INSERT dbo.PaymentMethods (IDPaymentMethod, Code, Name, Kind) VALUES (201, N'TARJETA_PRUEBA', N'Tarjeta', N'Card');
            UPDATE dbo.Payments SET IDPaymentMethod = 201 WHERE IDOrder = {_order};
            DELETE FROM dbo.PaymentDeposits WHERE IDPayment IN (SELECT IDPayment FROM dbo.Payments WHERE IDOrder = {_order});
            """);
        var before = Directory.Exists(database.ProofsDirectory) ? Directory.GetFiles(database.ProofsDirectory).Length : 0;

        var reply = await UploadAsync(_order, Png(), "DEP-CARD-1");

        Code(reply).ShouldBe("NO_PENDING_DEPOSIT");
        Directory.GetFiles(database.ProofsDirectory).Length.ShouldBe(before);
    }

    [Fact]
    public async Task Registers_one_proof_when_two_arrive_at_once()
    {
        var replies = await Task.WhenAll(UploadAsync(_order, Png(), "DEP-REF-1"), UploadAsync(_order, Png(), "DEP-REF-2"));

        replies.Count(reply => reply.Status == HttpStatusCode.Created).ShouldBe(1);
        replies.Count(reply => reply.Status == HttpStatusCode.UnprocessableEntity).ShouldBe(1);
        (await NumberAsync($"SELECT COUNT(*) FROM dbo.PaymentProofs WHERE IDPayment = {_payment}")).ShouldBe(1);
    }

    // El separador del formulario cambia en cada envío: la huella sale de sus campos y del archivo
    [Fact]
    public async Task Replays_a_repeated_upload_and_refuses_the_same_key_for_another_file()
    {
        var content = Png();
        var key = Guid.NewGuid().ToString("N");

        var first = await UploadAsync(_order, content, "DEP-REF-1", key: key);
        var repeated = await UploadAsync(_order, content, "DEP-REF-1", key: key);
        var changed = await UploadAsync(_order, Png(), "DEP-REF-1", key: key);

        first.Status.ShouldBe(HttpStatusCode.Created);
        repeated.Status.ShouldBe(HttpStatusCode.Created);
        repeated.Replayed.ShouldBeTrue();
        repeated.Body!.ToJsonString().ShouldBe(first.Body!.ToJsonString());
        changed.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        Code(changed).ShouldBe("IDEMPOTENCY_KEY_REUSED");
    }

    [Fact]
    public async Task Serves_a_proof_with_private_headers_to_its_owner_and_to_the_staff_only()
    {
        var content = Png();
        var proof = (await UploadAsync(_order, content, "DEP-REF-1")).Body!["idPaymentProof"]!.GetValue<int>();
        var own = $"/api/v1/orders/{_order}/payment/proofs/{proof}";
        var staff = $"/api/v1/admin/payments/{_payment}/proofs/{proof}";

        foreach (var (path, token) in new[] { (own, Token(_customer, "Customer")), (staff, Token(_operator, "Operator")) })
        {
            using var response = await DownloadAsync(path, token);

            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            response.Content.Headers.ContentType!.MediaType.ShouldBe("image/png");
            response.Content.Headers.ContentLength.ShouldBe(content.Length);
            response.Content.Headers.GetValues("Content-Disposition").Single().ShouldBe("inline; filename=\"recibo.png\"");
            response.Headers.CacheControl!.Private.ShouldBeTrue();
            response.Headers.CacheControl.NoStore.ShouldBeTrue();
            response.Headers.GetValues("X-Content-Type-Options").Single().ShouldBe("nosniff");
            response.Headers.GetValues("Content-Security-Policy").Single().ShouldBe("sandbox");
            (await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken)).ShouldBe(content);
        }

        foreach (var (path, token, status) in new[]
        {
            (own, Token(_other, "Customer"), HttpStatusCode.NotFound),
            ($"/api/v1/orders/{_second}/payment/proofs/{proof}", Token(_customer, "Customer"), HttpStatusCode.NotFound),
            ($"/api/v1/admin/payments/{_secondPayment}/proofs/{proof}", Token(_operator, "Operator"), HttpStatusCode.NotFound),
            (staff, Token(_customer, "Customer"), HttpStatusCode.Forbidden),
        })
        {
            using var response = await DownloadAsync(path, token);
            response.StatusCode.ShouldBe(status, path);
        }
    }

    [Fact]
    public async Task Stores_and_serves_a_proof_from_an_s3_bucket_without_writing_to_disk()
    {
        using var root = new DatabaseApiFactory(database.ConnectionString);
        var settings = await storage.CreateBucketAsync();
        using var host = _host = root.WithWebHostBuilder(builder =>
        {
            foreach (var (name, value) in settings)
            {
                builder.UseSetting(name, value);
            }
        });
        var onDisk = Directory.Exists(database.ProofsDirectory) ? Directory.GetFiles(database.ProofsDirectory).Length : 0;
        var content = Png();

        var uploaded = await UploadAsync(_order, content, "DEP-REF-S3");

        uploaded.Status.ShouldBe(HttpStatusCode.Created);
        var proof = uploaded.Body!["idPaymentProof"]!.GetValue<int>();
        using var response = await DownloadAsync($"/api/v1/orders/{_order}/payment/proofs/{proof}", Token(_customer, "Customer"));
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("image/png");
        response.Headers.GetValues("Content-Security-Policy").Single().ShouldBe("sandbox");
        (await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken)).ShouldBe(content);
        (Directory.Exists(database.ProofsDirectory) ? Directory.GetFiles(database.ProofsDirectory).Length : 0).ShouldBe(onDisk);
    }

    [Fact]
    public async Task Opens_another_attempt_after_a_rejection_and_only_one_at_a_time()
    {
        var path = $"/api/v1/orders/{_order}/payment/attempts";
        Code(await AttemptAsync(path)).ShouldBe("BUSINESS_RULE_VIOLATION");

        await RejectAsync();
        var reply = await AttemptAsync(path);

        reply.Status.ShouldBe(HttpStatusCode.Created);
        OpenApiContract.Load().Check("POST", path, 201, reply.Body).ShouldBeEmpty();
        var created = reply.Body!["idPayment"]!.GetValue<int>();
        created.ShouldNotBe(_payment);
        (await NumberAsync($"SELECT COUNT(*) FROM dbo.Payments AS p JOIN dbo.PaymentDeposits AS d ON d.IDPayment = p.IDPayment WHERE p.IDPayment = {created} AND p.IDPaymentStatus = 1 AND p.Amount = 200.00 AND p.ExpiresAt = '2030-01-01'"))
            .ShouldBe(1);
        Code(await AttemptAsync(path)).ShouldBe("BUSINESS_RULE_VIOLATION");
    }

    // El administrador puede crear otros métodos de depósito: sirven para subir el comprobante y el intento nuevo los conserva
    [Fact]
    public async Task Keeps_the_deposit_method_of_the_order_in_another_attempt()
    {
        await database.ExecuteAsync($"""
            INSERT dbo.PaymentMethods (IDPaymentMethod, Code, Name, Kind) VALUES (200, N'DEPOSITOS_PRUEBA', N'Otro deposito', N'Deposit');
            UPDATE dbo.Payments SET IDPaymentMethod = 200 WHERE IDPayment = {_payment};
            """);
        (await UploadAsync(_order, Png(), "DEP-REF-1")).Status.ShouldBe(HttpStatusCode.Created);
        await database.ExecuteAsync($"UPDATE dbo.Payments SET IDPaymentStatus = 4 WHERE IDPayment = {_payment}");

        var reply = await AttemptAsync($"/api/v1/orders/{_order}/payment/attempts");

        reply.Status.ShouldBe(HttpStatusCode.Created);
        (await NumberAsync($"SELECT IDPaymentMethod FROM dbo.Payments WHERE IDPayment = {reply.Body!["idPayment"]!.GetValue<int>()}"))
            .ShouldBe(200);
    }

    // MaxDepositAttempts es 3: con dos rechazos queda un intento, con tres ya no hay ni intento nuevo ni comprobante
    [Theory]
    [InlineData(1, HttpStatusCode.Created)]
    [InlineData(2, HttpStatusCode.UnprocessableEntity)]
    public async Task Admits_another_attempt_only_below_the_limit_of_rejections(int earlier, HttpStatusCode status)
    {
        await RejectedBeforeAsync(earlier);
        await RejectAsync();

        var reply = await AttemptAsync($"/api/v1/orders/{_order}/payment/attempts");

        reply.Status.ShouldBe(status);
        if (status != HttpStatusCode.Created)
        {
            Code(reply).ShouldBe("DEPOSIT_ATTEMPTS_EXCEEDED");
        }
    }

    [Fact]
    public async Task Refuses_a_proof_when_the_order_used_all_its_attempts()
    {
        await RejectedBeforeAsync(3);

        var reply = await UploadAsync(_order, Png(), "DEP-REF-1");

        reply.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        Code(reply).ShouldBe("DEPOSIT_ATTEMPTS_EXCEEDED");
        (await NumberAsync($"SELECT COUNT(*) FROM dbo.PaymentProofs WHERE IDPayment = {_payment}")).ShouldBe(0);
    }

    // La cuenta del intento anterior solo se repite si sigue activa: si no, se elige al subir el comprobante
    [Fact]
    public async Task Does_not_repeat_a_removed_account_in_another_attempt()
    {
        await RejectAsync();
        await database.ExecuteAsync($"UPDATE dbo.PaymentDeposits SET IDBankAccount = {_closedAccount} WHERE IDPayment = {_payment}");

        var reply = await AttemptAsync($"/api/v1/orders/{_order}/payment/attempts");

        reply.Status.ShouldBe(HttpStatusCode.Created);
        (await NumberAsync($"SELECT COUNT(*) FROM dbo.PaymentDeposits WHERE IDPayment = {reply.Body!["idPayment"]!.GetValue<int>()} AND IDBankAccount IS NULL"))
            .ShouldBe(1);
    }

    // Un error que no es un rechazo de negocio no dice si el registro llegó a confirmarse: el archivo se queda para el barrido
    [Fact]
    public async Task Keeps_the_file_when_the_database_fails_unexpectedly()
    {
        await database.ExecuteAsync("""
            EXEC (N'CREATE TRIGGER dbo.TR_Prueba_FalloAlRegistrar ON dbo.PaymentProofs AFTER INSERT AS
                  IF EXISTS (SELECT 1 FROM inserted WHERE OriginalFileName = N''falla.png'') THROW 51000, ''Fallo provocado'', 1;');
            """);
        var content = Png();

        var reply = await UploadAsync(_order, content, "DEP-REF-1", name: "falla.png");

        reply.Status.ShouldBe(HttpStatusCode.InternalServerError);
        (await NumberAsync($"SELECT IDPaymentStatus FROM dbo.Payments WHERE IDPayment = {_payment}")).ShouldBe(1);
        Directory.GetFiles(database.ProofsDirectory).Count(path => File.ReadAllBytes(path).SequenceEqual(content)).ShouldBe(1);
    }

    [Theory]
    [InlineData("UPDATE dbo.Reservations SET ExpiresAt = '2026-03-01' WHERE IDUser IN (SELECT IDUser FROM dbo.Users WHERE Email = N'cliente@depositos.test')", null, HttpStatusCode.Conflict, "RESERVATION_EXPIRED")]
    [InlineData("UPDATE dbo.Orders SET IDOrderStatus = 2, PaidAt = '2026-03-01' WHERE OrderNumber = N'DEP-0001'", null, HttpStatusCode.UnprocessableEntity, "BUSINESS_RULE_VIOLATION")]
    [InlineData(null, "{\"idBankAccount\":999999}", HttpStatusCode.NotFound, "NOT_FOUND")]
    [InlineData(null, "{\"idBankAccount\":0}", HttpStatusCode.BadRequest, "VALIDATION_ERROR")]
    public async Task Refuses_an_attempt_that_the_order_does_not_admit(string? arrange, string? body, HttpStatusCode status, string code)
    {
        await RejectAsync();
        if (arrange is not null)
        {
            await database.ExecuteAsync(arrange);
        }

        var reply = await AttemptAsync($"/api/v1/orders/{_order}/payment/attempts", body ?? "{}");

        reply.Status.ShouldBe(status);
        Code(reply).ShouldBe(code);
    }

    // Las sentencias de las escrituras con la cuenta de la aplicación: sin las concesiones de V0063 fallarían
    [Theory]
    [InlineData("SELECT StorageKey, Sha256Hash FROM dbo.PaymentProofs")]
    [InlineData("INSERT dbo.PaymentProofs (IDPayment, OriginalFileName, StorageKey, MimeType, SizeBytes, Sha256Hash, IDUser, UploadedAt) SELECT IDPayment, N'a', N'x', N'image/png', 1, REPLICATE('a', 64), 1, SYSUTCDATETIME() FROM dbo.Payments WHERE 1 = 0")]
    [InlineData("UPDATE dbo.Payments SET IDPaymentStatus = 2 WHERE 1 = 0")]
    [InlineData("UPDATE dbo.PaymentDeposits SET ReferenceNumber = N'a', DepositDate = '2026-01-01', DepositedAmount = 1 WHERE 1 = 0")]
    [InlineData("SELECT p.IDOrder FROM dbo.Payments AS p WITH (UPDLOCK, ROWLOCK) JOIN dbo.Orders AS o ON o.IDOrder = p.IDOrder WHERE 1 = 0")]
    [InlineData("SELECT Total FROM dbo.Orders WITH (UPDLOCK, ROWLOCK) WHERE 1 = 0")]
    [InlineData("SELECT COUNT(*) FROM dbo.Payments WITH (INDEX(IX_Payments_Order)) WHERE IDOrder = 0 AND IDPaymentStatus = 4")]
    public async Task The_application_account_can_run_the_writes(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldBeNull();

    // Cada archivo distinto: la huella se compara entre pagos
    private static byte[] Png() => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. Guid.NewGuid().ToByteArray()];

    private string Stored(string key) => Path.Combine(database.ProofsDirectory, key);

    private static string Token(int user, string role) => TestTokens.Sign(subject: user.ToString(CultureInfo.InvariantCulture), role: role);

    private static string? Code(ApiWriteResponse reply) => reply.Body?["error"]?["code"]?.GetValue<string>();

    private async Task<ApiWriteResponse> UploadAsync(
        int order, byte[] content, string reference, string date = "2026-03-01", string amount = "200.00", string name = "recibo.png",
        int? user = null, string? key = null, string? account = null)
    {
        using var client = CreateClient();
        using var form = new MultipartFormDataContent
        {
            { new StringContent(reference), "referenceNumber" },
            { new StringContent(date), "depositDate" },
            { new StringContent(amount), "depositedAmount" },
        };
        // Sin indicarla se manda la primera cuenta; vacía, no se manda ninguna
        if ((account ??= _account.ToString(CultureInfo.InvariantCulture)).Length > 0)
        {
            form.Add(new StringContent(account), "idBankAccount");
        }

        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(file, "file", name);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/orders/{order}/payment/proofs") { Content = form };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(user ?? _customer, "Customer"));
        request.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString("N"));

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        return new ApiWriteResponse(
            response.StatusCode, text.Length == 0 ? null : JsonNode.Parse(text), response.Headers.Contains("Idempotent-Replayed"), null);
    }

    private HttpClient CreateClient() => _host?.CreateClient() ?? database.CreateClient(clock: Clock);

    private async Task<HttpResponseMessage> DownloadAsync(string path, string token)
    {
        using var client = CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private Task<ApiWriteResponse> AttemptAsync(string path, string body = "{}") => ApiClient.SendAsync(
        database, HttpMethod.Post, path, Token(_customer, "Customer"), body, Guid.NewGuid().ToString("N"));

    // Un pago se rechaza desde la revisión: la base no admite el salto directo
    private Task RejectAsync() => database.ExecuteAsync(
        $"UPDATE dbo.Payments SET IDPaymentStatus = 2 WHERE IDPayment = {_payment}; UPDATE dbo.Payments SET IDPaymentStatus = 4 WHERE IDPayment = {_payment}");

    private async Task RejectedBeforeAsync(int count)
    {
        for (var attempt = 0; attempt < count; attempt++)
        {
            await database.ExecuteAsync($"""
                INSERT dbo.Payments (IDOrder, IDPaymentMethod, IDPaymentStatus, Amount, IdempotencyKey, ExpiresAt, CreatedAt)
                VALUES ({_order}, 2, 4, 200.00, N'DEP-rejected-{_order}-{attempt}', '2030-01-01', '2026-03-01T09:00:00');
                """);
        }
    }

    private async Task<int> NumberAsync(string query) => Convert.ToInt32((await database.QueryAsync($"SELECT Value = ({query})"))[0]["Value"], CultureInfo.InvariantCulture);
}
