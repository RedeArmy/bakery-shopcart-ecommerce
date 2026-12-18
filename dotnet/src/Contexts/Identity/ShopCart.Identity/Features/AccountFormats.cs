using System.Text.RegularExpressions;
using ShopCart.WebKernel;

namespace ShopCart.Identity.Features;

/// <summary>Los formatos de los datos de una cuenta, los mismos que aplicaba Zod en Express.</summary>
internal static partial class AccountFormats
{
    [GeneratedRegex(@"^(?!\.)(?!.*\.\.)[A-Za-z0-9_'+\-\.]*[A-Za-z0-9_+-]@([A-Za-z0-9][A-Za-z0-9\-]*\.)+[A-Za-z]{2,}\z")]
    private static partial Regex EmailFormat();

    // El mismo formato del teléfono que aplicaba Zod en Express
    [GeneratedRegex(@"^[0-9+() -]{6,20}\z")]
    private static partial Regex PhoneFormat();

    /// <summary>El teléfono recortado, o nulo si no viene; el formato es el de Express.</summary>
    public static string? ReadPhone(BodyReader body)
    {
        var phone = body.OptionalTrimmed("phone");
        if (phone is not null && !PhoneFormat().IsMatch(phone))
        {
            body.Fail("phone", "phone must have 6 to 20 digits, spaces or + ( ) -");
        }

        return phone;
    }

    /// <summary>El correo recortado y en minúsculas, que es como se guarda y se busca.</summary>
    public static string ReadEmail(BodyReader body)
    {
        var email = body.RequiredText("email", 256).ToLowerInvariant();
        if (email.Length > 0 && !EmailFormat().IsMatch(email))
        {
            body.Fail("email", "Invalid email address");
        }

        return email;
    }
}
