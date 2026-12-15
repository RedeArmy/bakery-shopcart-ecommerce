using NetArchTest.Rules;
using ShopCart.Architecture.Tests.Fixtures;
using Shouldly;

namespace ShopCart.Architecture.Tests;

/// <summary>Una regla que nunca falla no protege nada: aquí se comprueba que detecta una violación real.</summary>
public sealed class RulesCanFailTests
{
    [Fact]
    public void The_dependency_rule_reports_a_type_that_uses_a_framework()
    {
        var result = Types.InAssembly(typeof(ViolatingType).Assembly)
            .That()
            .ResideInNamespace("ShopCart.Architecture.Tests.Fixtures")
            .ShouldNot()
            .HaveDependencyOn("Microsoft.AspNetCore")
            .GetResult();

        result.IsSuccessful.ShouldBeFalse();
        result.FailingTypeNames.ShouldContain(typeof(ViolatingType).FullName!);
    }
}
