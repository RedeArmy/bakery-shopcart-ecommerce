using ShopCart.SharedKernel;

namespace ShopCart.Platform.Domain;

/// <summary>Cómo se identifica este servicio ante quien lo consulta y en la telemetría.</summary>
public sealed record ServiceIdentity
{
    private ServiceIdentity(string name, string version)
    {
        Name = name;
        Version = version;
    }

    public string Name { get; }

    public string Version { get; }

    public static Result<ServiceIdentity> Create(string? name, string? version)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Result.Failure<ServiceIdentity>(new DomainError("SERVICE_NAME_REQUIRED", "The service needs a name."));
        }

        if (string.IsNullOrWhiteSpace(version))
        {
            return Result.Failure<ServiceIdentity>(new DomainError("SERVICE_VERSION_REQUIRED", "The service needs a version."));
        }

        return Result.Success(new ServiceIdentity(name.Trim(), version.Trim()));
    }
}
