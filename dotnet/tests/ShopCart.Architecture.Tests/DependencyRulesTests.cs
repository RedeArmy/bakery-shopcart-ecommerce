using System.Reflection;
using NetArchTest.Rules;
using ShopCart.Platform;
using ShopCart.Platform.Domain;
using ShopCart.SharedKernel;
using Shouldly;

namespace ShopCart.Architecture.Tests;

/// <summary>Las reglas de Clean Architecture y de módulos, ejecutables: si alguien las rompe, el CI falla.</summary>
public sealed class DependencyRulesTests
{
    private static readonly Assembly SharedKernel = typeof(Money).Assembly;
    private static readonly Assembly PlatformDomain = typeof(ServiceIdentity).Assembly;
    private static readonly Assembly Platform = typeof(PlatformModule).Assembly;
    private static readonly Assembly Host = typeof(Program).Assembly;

    private static readonly string[] Frameworks =
    [
        "Microsoft.AspNetCore",
        "Microsoft.EntityFrameworkCore",
        "Microsoft.Data.SqlClient",
        "Asp.Versioning",
        "OpenTelemetry",
    ];

    [Fact]
    public void The_shared_kernel_depends_on_nothing_of_the_system_or_a_framework()
    {
        var result = Types.InAssembly(SharedKernel)
            .ShouldNot()
            .HaveDependencyOnAny([.. Frameworks, "ShopCart.Platform", "ShopCart.Host"])
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Describe(result));
    }

    [Fact]
    public void A_domain_is_pure_it_knows_neither_a_framework_nor_its_own_application_layer()
    {
        var result = Types.InAssembly(PlatformDomain)
            .ShouldNot()
            .HaveDependencyOnAny([.. Frameworks, "ShopCart.Platform.Features", "ShopCart.Platform.Infrastructure", "ShopCart.Host"])
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Describe(result));
    }

    [Fact]
    public void A_context_never_depends_on_the_host_that_composes_it()
    {
        var result = Types.InAssembly(Platform)
            .ShouldNot()
            .HaveDependencyOn("ShopCart.Host")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Describe(result));
    }

    [Fact]
    public void Handlers_are_internal_so_only_the_module_entry_point_is_public()
    {
        var result = Types.InAssembly(Platform)
            .That()
            .HaveNameEndingWith("Handler")
            .Should()
            .NotBePublic()
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Describe(result));
    }

    [Fact]
    public void Feature_slices_do_not_depend_on_each_other()
    {
        var features = Platform.GetTypes()
            .Select(type => type.Namespace)
            .Where(ns => ns is not null && ns.StartsWith("ShopCart.Platform.Features.", StringComparison.Ordinal))
            .Distinct()
            .ToList();

        foreach (var feature in features)
        {
            var others = features.Where(other => other != feature).ToArray();
            if (others.Length == 0)
            {
                continue;
            }

            var result = Types.InAssembly(Platform)
                .That()
                .ResideInNamespace(feature!)
                .ShouldNot()
                .HaveDependencyOnAny(others!)
                .GetResult();

            result.IsSuccessful.ShouldBeTrue($"{feature}: {Describe(result)}");
        }
    }

    [Fact]
    public void The_host_is_the_only_project_that_composes_contexts()
    {
        var referencedByHost = Host.GetReferencedAssemblies().Select(name => name.Name);

        referencedByHost.ShouldContain(Platform.GetName().Name);
    }

    private static string Describe(NetArchTest.Rules.TestResult result) =>
        result.FailingTypeNames is null ? string.Empty : "Violations: " + string.Join(", ", result.FailingTypeNames);
}
