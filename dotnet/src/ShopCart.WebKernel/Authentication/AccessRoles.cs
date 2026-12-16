namespace ShopCart.WebKernel.Authentication;

/// <summary>Los roles que lleva el token de acceso, con los mismos nombres que emite Express.</summary>
public static class AccessRoles
{
    public const string Customer = "Customer";
    public const string Operator = "Operator";
    public const string Administrator = "Administrator";

    internal static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal) { Customer, Operator, Administrator };
}
