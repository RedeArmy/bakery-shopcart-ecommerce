using System.Reflection;
using Asp.Versioning;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Console;
using ShopCart.Audit;
using ShopCart.Branches;
using ShopCart.Cart;
using ShopCart.Catalogue;
using ShopCart.Coupons;
using ShopCart.Dashboard;
using ShopCart.Host.Infrastructure;
using ShopCart.Host.Infrastructure.Mail;
using ShopCart.Identity;
using ShopCart.Inventory;
using ShopCart.Orders;
using ShopCart.Payments;
using ShopCart.Platform;
using ShopCart.Platform.Domain;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.Idempotency;
using ShopCart.WebKernel.RateLimiting;

// Modo de sonda para el HEALTHCHECK del contenedor: consulta el servicio en marcha y termina sin arrancar otro
if (args.Contains(HealthProbe.Argument))
{
    return await HealthProbe.RunAsync();
}

var builder = WebApplication.CreateBuilder(args);

// Cada línea de la consola pasa por la lista de redacción: ni una credencial ni un token llegan al registro (G-15)
builder.Logging.AddConsole(options => options.FormatterName = RedactingConsoleFormatter.FormatterName);
builder.Logging.AddConsoleFormatter<RedactingConsoleFormatter, ConsoleFormatterOptions>();
// ASP.NET Core escribe la dirección completa de cada petición, con su cadena de consulta: la sustituye AccessLogMiddleware, que escribe la ruta
builder.Logging.AddFilter(AccessLogMiddleware.FrameworkRequestCategory, LogLevel.Warning);

// La identidad del servicio sale del ensamblado: una sola fuente para la API, la telemetría y los registros
var version = typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";
var identity = ServiceIdentity.Create("shopcart-api", version).Value;

builder.Services.AddSingleton(identity);
builder.Services.AddSingleton<ApplicationDatabase>();
Func<IServiceProvider, string> connectionString = provider => provider.GetRequiredService<ApplicationDatabase>().ConnectionString;
builder.Services.AddSingleton<IClock, SystemClock>();

// Errores como Problem Details (RFC 9457): nunca se devuelve una traza de pila al cliente
builder.Services.AddExceptionHandler<ClientCancellationExceptionHandler>();
builder.Services.AddExceptionHandler<DatabaseBusyExceptionHandler>();
builder.Services.AddProblemDetails(options =>
    options.CustomizeProblemDetails = context =>
        context.ProblemDetails.Extensions["traceId"] = System.Diagnostics.Activity.Current?.TraceId.ToString() ?? context.HttpContext.TraceIdentifier);

// Versionado por segmento de ruta (/api/v1/...), con un documento OpenAPI por versión
builder.Services
    .AddApiVersioning(options =>
    {
        options.DefaultApiVersion = new ApiVersion(1, 0);
        options.AssumeDefaultVersionWhenUnspecified = false;
        options.ReportApiVersions = true;
        options.ApiVersionReader = new UrlSegmentApiVersionReader();
    })
    .AddApiExplorer(options =>
    {
        options.GroupNameFormat = "'v'VVV";
        // La ruta publicada en el documento lleva el número real (/api/v1/...), no la plantilla
        options.SubstituteApiVersionInUrl = true;
    })
    .AddOpenApi();

// Datos comunes de todos los documentos (uno por versión)
builder.Services.ConfigureAll<OpenApiOptions>(options => options.AddDocumentTransformer((document, _, _) =>
{
    document.Info.Title = "ShopCart API";
    document.Info.Description = "Online bakery shop: catalogue, cart, checkout, orders, payments and reports.";
    return Task.CompletedTask;
}));

// Lo que está justo delante (nginx, o la entrada de la plataforma) pone la dirección que ve al final de X-Forwarded-For, así que el
// cliente no puede falsearla. Se confía en un salto y en cualquier origen de ese salto. Detrás de un proxy ajeno la dirección del
// cliente la dice EdgeMiddleware, y solo a quien trae el secreto (ADR-0048).
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});
builder.Services.AddSingleton(provider => EdgeSettings.From(provider.GetRequiredService<IConfiguration>()));
builder.Services.AddRateLimiting();
builder.Services.AddSingleton<SqlRateLimitStore>();
builder.Services.AddSingleton<ISharedRateLimitStore>(provider => provider.GetRequiredService<SqlRateLimitStore>());
builder.Services.AddSingleton<RateLimitPurge>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<RateLimitPurge>());
builder.Services.AddSingleton<IIdempotencyStore, SqlIdempotencyStore>();
builder.Services.AddSingleton<IdempotencyPurge>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<IdempotencyPurge>());
builder.Services.AddSingleton<IAccessTokenState, SqlAccessTokenState>();
builder.Services.AddSingleton(provider => MailSettings.Read(provider.GetRequiredService<IConfiguration>()));
builder.Services.AddSingleton<IMailSender, SmtpMailSender>();
builder.Services.AddSingleton<MailComposer>();
builder.Services.AddSingleton<OutboxDispatcher>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<OutboxDispatcher>());
builder.Services.AddSingleton<OutboxPurge>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<OutboxPurge>());
builder.Services.AddSingleton<UserTokenPurge>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<UserTokenPurge>());
builder.Services.AddAccessTokenAuthentication();

// «live» no toca ninguna dependencia (reiniciar el contenedor no arregla una base caída); «ready» sí, y decide si la réplica recibe tráfico
builder.Services.AddHealthChecks()
    .Add(new HealthCheckRegistration("database", provider => new DatabaseReadyCheck(
        connectionString(provider), provider.GetRequiredService<ILogger<DatabaseReadyCheck>>()), null, ["ready"]));
builder.Services.AddShopCartTelemetry(builder.Configuration, identity);
builder.Services.AddPlatform();
builder.Services.AddBranches(connectionString);
builder.Services.AddInventory(connectionString);
builder.Services.AddCoupons(connectionString);
builder.Services.AddCart(connectionString);
builder.Services.AddCatalogue(connectionString);
builder.Services.AddAudit(connectionString);
builder.Services.AddDashboard(connectionString);
builder.Services.AddIdentity(connectionString);
builder.Services.AddOrders(connectionString);
builder.Services.AddPayments(connectionString);

var app = builder.Build();

// Modo de copia de seguridad: copia los comprobantes a una carpeta y termina sin atender peticiones ni arrancar trabajos (ADR-0049)
if (app.Configuration["copy-proofs"] is { Length: > 0 } backupFolder)
{
    var (copied, present) = await app.Services.CopyProofsAsync(backupFolder, CancellationToken.None);
    Console.WriteLine($"Proofs copied: {copied}. Already in the folder: {present}.");
    return 0;
}

app.UseForwardedHeaders();
app.UseMiddleware<RequestIdMiddleware>();
app.UseMiddleware<AccessLogMiddleware>();
app.UseExceptionHandler();
app.UseStatusCodePages();
// Un correo a medias configurar detiene el arranque
_ = app.Services.GetRequiredService<MailSettings>();
// Se lee al arrancar: un secreto demasiado corto detiene el host
if (app.Services.GetRequiredService<EdgeSettings>().Enabled)
{
    app.UseMiddleware<EdgeMiddleware>();
}

app.UseAuthentication();
app.UseAuthorization();

// Una sola fuente de la especificación: el JSON por versión. Swagger UI solo la muestra y no existe en producción
app.MapOpenApi().WithDocumentPerVersion();
if (!app.Environment.IsProduction())
{
    app.UseSwaggerUI(options =>
    {
        options.RoutePrefix = "swagger";
        options.SwaggerEndpoint("/openapi/v1.json", "ShopCart API v1");
    });
}

// El mismo cuerpo que daba Express (openapi.yaml). Sin versiones ni motivos: la sonda es pública y eso queda en el registro
app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = _ => false,
    ResponseWriter = (context, _) => context.Response.WriteAsJsonAsync(new { status = "ok" }),
});
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready"),
    ResponseWriter = (context, report) => context.Response.WriteAsJsonAsync(new
    {
        status = report.Status == HealthStatus.Healthy ? "ok" : "unavailable",
        checks = report.Entries.Values.First().Data,
    }),
});
app.MapPlatform();
app.MapBranches();
app.MapCatalogue();
app.MapInventory();
app.MapCoupons();
app.MapCart();
app.MapIdentity();
app.MapAudit();
app.MapDashboard();
app.MapOrders();
app.MapPayments();
// Una ruta de la API que no existe, o un método que una ruta no admite, responde con el formato de error del contrato
app.MapFallback("/api/{**path}", (HttpContext context) => ApiResults.Failure(context, StatusCodes.Status404NotFound,
    "ROUTE_NOT_FOUND", $"Route {context.Request.Method} {context.Request.Path} does not exist"));

await app.RunAsync();
return 0;

// Visible para las pruebas de aceptación (WebApplicationFactory necesita un tipo de clase, no estático)
#pragma warning disable S1118, CA1515
public partial class Program;
#pragma warning restore S1118, CA1515
