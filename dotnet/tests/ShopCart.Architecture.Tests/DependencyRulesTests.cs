using System.Reflection;
using NetArchTest.Rules;
using ShopCart.Audit;
using ShopCart.Branches;
using ShopCart.Cart;
using ShopCart.Catalogue;
using ShopCart.Coupons;
using ShopCart.Dashboard;
using ShopCart.Identity;
using ShopCart.Inventory;
using ShopCart.Orders;
using ShopCart.Payments;
using ShopCart.PersistenceKernel;
using ShopCart.Platform;
using ShopCart.Platform.Domain;
using ShopCart.Pricing.Domain;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using Shouldly;

namespace ShopCart.Architecture.Tests;

/// <summary>Las reglas de Clean Architecture y de módulos, ejecutables: si alguien las rompe, el CI falla.</summary>
public sealed class DependencyRulesTests
{
    private static readonly Assembly SharedKernel = typeof(Money).Assembly;
    private static readonly Assembly PlatformDomain = typeof(ServiceIdentity).Assembly;
    private static readonly Assembly Platform = typeof(PlatformModule).Assembly;
    private static readonly Assembly Branches = typeof(BranchesModule).Assembly;
    private static readonly Assembly Catalogue = typeof(CatalogueModule).Assembly;
    private static readonly Assembly Identity = typeof(IdentityModule).Assembly;
    private static readonly Assembly Audit = typeof(AuditModule).Assembly;
    private static readonly Assembly Dashboard = typeof(DashboardModule).Assembly;
    private static readonly Assembly Orders = typeof(OrdersModule).Assembly;
    private static readonly Assembly Payments = typeof(PaymentsModule).Assembly;
    private static readonly Assembly Inventory = typeof(InventoryModule).Assembly;
    private static readonly Assembly Coupons = typeof(CouponsModule).Assembly;
    private static readonly Assembly Cart = typeof(CartModule).Assembly;
    private static readonly Assembly Pricing = typeof(CartPricing).Assembly;
    private static readonly Assembly WebKernel = typeof(ApiResults).Assembly;
    private static readonly Assembly PersistenceKernel = typeof(AuditRow).Assembly;
    private static readonly Assembly Host = typeof(Program).Assembly;

    /// <summary>Los ensamblados de aplicación de cada contexto: las reglas de capas valen para todos, no para uno.</summary>
    private static readonly string[] AllContexts = ["Platform", "Branches", "Catalogue", "Identity", "Audit", "Dashboard", "Payments", "Inventory", "Coupons", "Pricing", "Cart", "Orders"];

    public static TheoryData<string> ContextNames => new(AllContexts);

    private static Assembly ContextAssembly(string name) => name switch
    {
        "Platform" => Platform,
        "Branches" => Branches,
        "Catalogue" => Catalogue,
        "Identity" => Identity,
        "Audit" => Audit,
        "Dashboard" => Dashboard,
        "Payments" => Payments,
        "Inventory" => Inventory,
        "Coupons" => Coupons,
        "Pricing" => Pricing,
        "Cart" => Cart,
        "Orders" => Orders,
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    private static readonly string[] Frameworks =
    [
        "Microsoft.AspNetCore",
        "Microsoft.EntityFrameworkCore",
        "Microsoft.Data.SqlClient",
        "Asp.Versioning",
        "OpenTelemetry",
    ];

    [Fact]
    public void The_pricing_rules_are_pure_they_depend_on_no_framework_and_no_other_context()
    {
        var result = Types.InAssembly(Pricing)
            .ShouldNot()
            .HaveDependencyOnAny([.. Frameworks, "ShopCart.Platform", "ShopCart.WebKernel", "ShopCart.PersistenceKernel", "ShopCart.Host"])
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Describe(result));
    }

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
        referencedByHost.ShouldContain(Catalogue.GetName().Name);
        referencedByHost.ShouldContain(Identity.GetName().Name);
        referencedByHost.ShouldContain(Audit.GetName().Name);
        referencedByHost.ShouldContain(Dashboard.GetName().Name);
    }

    [Theory]
    [MemberData(nameof(ContextNames))]
    public void Contexts_never_depend_on_each_other_they_only_meet_in_the_host(string context)
    {
        // Pricing no es un contexto más: son las reglas de importes que los contextos comparten, y no depende de ninguno
        var others = AllContexts.Where(name => name != context && name != "Pricing").Select(name => $"ShopCart.{name}").ToArray();

        var result = Types.InAssembly(ContextAssembly(context)).ShouldNot().HaveDependencyOnAny(others).GetResult();

        result.IsSuccessful.ShouldBeTrue(Describe(result));
    }

    [Theory]
    [MemberData(nameof(ContextNames))]
    public void Entity_framework_stays_in_the_infrastructure_of_a_context_and_out_of_the_endpoints(string context)
    {
        var result = Types.InAssembly(ContextAssembly(context))
            .That()
            .HaveNameEndingWith("Endpoint")
            .ShouldNot()
            .HaveDependencyOn("Microsoft.EntityFrameworkCore")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Describe(result));
    }

    [Fact]
    public void The_web_kernel_serves_the_contexts_and_knows_none_of_them_nor_the_host()
    {
        var result = Types.InAssembly(WebKernel)
            .ShouldNot()
            .HaveDependencyOnAny("ShopCart.Platform", "ShopCart.Branches", "ShopCart.Catalogue", "ShopCart.Identity", "ShopCart.Audit", "ShopCart.Dashboard", "ShopCart.Inventory", "ShopCart.Coupons", "ShopCart.Pricing", "ShopCart.Cart", "ShopCart.Host", "Microsoft.EntityFrameworkCore")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Describe(result));
    }

    [Fact]
    public void The_persistence_kernel_serves_the_contexts_and_knows_none_of_them_nor_the_web()
    {
        var others = AllContexts.Select(name => $"ShopCart.{name}").ToArray();

        var result = Types.InAssembly(PersistenceKernel)
            .ShouldNot()
            .HaveDependencyOnAny([.. others, "ShopCart.Host", "ShopCart.WebKernel", "Microsoft.AspNetCore"])
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Describe(result));
    }

    private static string Describe(NetArchTest.Rules.TestResult result) =>
        result.FailingTypeNames is null ? string.Empty : "Violations: " + string.Join(", ", result.FailingTypeNames);
}
