using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// El contrato (<c>docs/api/openapi/openapi.yaml</c>) describe exactamente las operaciones que se sirven: ni una ruta sin
/// documentar ni una operación documentada que no exista.
/// </summary>
public sealed partial class ContractRoutesTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    // Fuera del contrato a propósito: el diagnóstico de la plataforma y el aviso que manda el proveedor de tarjeta, que no es de la tienda
    private static readonly string[] Undocumented = ["GET /api/v1/platform/info", "POST /webhooks/{}"];

    [Fact]
    public void The_contract_describes_exactly_the_operations_the_application_serves()
    {
        using var client = factory.CreateClient();
        var served = factory.Services.GetServices<EndpointDataSource>()
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Select(endpoint => (Path: Normalise(endpoint.RoutePattern.RawText!), Methods: endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods))
            .Where(route => route.Path.StartsWith("/api/v1/", StringComparison.Ordinal) || route.Path.StartsWith("/health/", StringComparison.Ordinal)
                || route.Path.StartsWith("/webhooks/", StringComparison.Ordinal))
            // Las sondas responden a cualquier método; la ruta de «no existe» no es una operación
            .Where(route => !route.Path.Contains('*', StringComparison.Ordinal))
            .SelectMany(route => (route.Methods ?? ["GET"]).Select(method => $"{method} {route.Path}"))
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();
        var documented = OpenApiContract.Load().Operations()
            .Select(operation => $"{operation.Method} {Normalise(operation.Path)}")
            .Order(StringComparer.Ordinal)
            .ToList();

        served.Except(documented).Except(Undocumented).ShouldBeEmpty("served and not in the contract");
        documented.Except(served).ShouldBeEmpty("in the contract and not served");
    }

    // Los nombres y las restricciones de los parámetros no cambian la operación, y la versión de la ruta es la 1
    private static string Normalise(string path) =>
        "/" + Parameter().Replace(path.Replace("v{version:apiVersion}", "v1", StringComparison.Ordinal), "{}").Trim('/');

    [GeneratedRegex(@"\{[^}]*\}", RegexOptions.None, 1000)]
    private static partial Regex Parameter();
}
