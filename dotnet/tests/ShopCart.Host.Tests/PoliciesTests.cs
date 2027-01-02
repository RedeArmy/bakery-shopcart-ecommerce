using ShopCart.SharedKernel;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>La versión de los términos se escribe en dos sitios: si no coinciden, nadie podría registrarse ni pedir (TD-44).</summary>
public sealed class PoliciesTests
{
    [Fact]
    public void The_web_application_sends_the_version_the_api_asks_for()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !Directory.Exists(Path.Combine(folder.FullName, "frontend")))
        {
            folder = folder.Parent;
        }

        var text = File.ReadAllText(Path.Combine(folder.ShouldNotBeNull().FullName, "frontend", "src", "shared", "legal", "version.ts"));

        text.ShouldContain($"TERMS_VERSION = '{Policies.Version}'");
    }
}
