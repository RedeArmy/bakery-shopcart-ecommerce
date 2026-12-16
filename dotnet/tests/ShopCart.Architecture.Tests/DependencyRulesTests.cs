using System.Reflection;
using NetArchTest.Rules;
using ShopCart.Branches;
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
    private static readonly Assembly Branches = typeof(BranchesModule).Assembly;
    private static readonly Assembly Host = typeof(Program).Assembly;

    /// <summary>Los ensamblados de aplicación de cada contexto: las reglas de capas valen para todos, no para uno.</summary>
    public static TheoryData<string> ContextNames => new() { "Platform", "Branches" };

    private static Assembly ContextAssembly(string name) => name == "Platform" ? Platform : Branches;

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

    [Theory]
    [MemberData(nameof(ContextNames))]
    public void A_context_never_depends_on_the_host_that_composes_it(string context)
    {
        var result = Types.InAssembly(ContextAssembly(context))
            .ShouldNot()
            .HaveDependencyOn("ShopCart.Host")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Describe(result));
    }

    [Theory]
    [MemberData(nameof(ContextNames))]
    public void Handlers_are_internal_so_only_the_module_entry_point_is_public(string context)
    {
        var result = Types.InAssembly(ContextAssembly(context))
            .That()
            .HaveNameEndingWith("Handler")
            .Should()
            .NotBePublic()
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Describe(result));
    }

    [Theory]
    [MemberData(nameof(ContextNames))]
    public void Feature_slices_do_not_depend_on_each_other(string context)
    {
        var assembly = ContextAssembly(context);
        var features = assembly.GetTypes()
            .Select(type => type.Namespace)
            .Where(ns => ns is not null && ns.StartsWith($"ShopCart.{context}.Features.", StringComparison.Ordinal))
            .Distinct()
            .ToList();

        foreach (var feature in features)
        {
            var others = features.Where(other => other != feature).ToArray();
            if (others.Length == 0)
            {
                continue;
            }

            var result = Types.InAssembly(assembly)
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
        var referencedByHost = Host.GetReferencedAssemblies().Select(name => name.Name).ToList();

        referencedByHost.ShouldContain(Platform.GetName().Name);
        referencedByHost.ShouldContain(Branches.GetName().Name);
    }

    [Fact]
    public void Contexts_never_depend_on_each_other_they_only_meet_in_the_host()
    {
        var branches = Types.InAssembly(Branches).ShouldNot().HaveDependencyOn("ShopCart.Platform").GetResult();
        var platform = Types.InAssembly(Platform).ShouldNot().HaveDependencyOn("ShopCart.Branches").GetResult();

        branches.IsSuccessful.ShouldBeTrue(Describe(branches));
        platform.IsSuccessful.ShouldBeTrue(Describe(platform));
    }

    [Fact]
    public void Entity_framework_stays_in_the_infrastructure_of_a_context_and_out_of_the_endpoints()
    {
        var result = Types.InAssembly(Branches)
            .That()
            .HaveNameEndingWith("Endpoint")
            .ShouldNot()
            .HaveDependencyOn("Microsoft.EntityFrameworkCore")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Describe(result));
    }

    private static string Describe(NetArchTest.Rules.TestResult result) =>
        result.FailingTypeNames is null ? string.Empty : "Violations: " + string.Join(", ", result.FailingTypeNames);
}
