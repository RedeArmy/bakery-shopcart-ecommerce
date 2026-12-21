namespace ShopCart.Cart.Domain;

/// <summary>Una línea del carrito que se fusiona: la variante, cuántos paquetes y la inscripción.</summary>
public sealed record MergeLine(int VariantId, int Quantity, string? Inscription);

/// <summary>
/// Lo que pasa con los dos carritos al iniciar sesión. Corre al iniciar sesión, así que nunca falla por falta de existencia: ajusta en
/// silencio. Es la regla de <c>SP_Cart_MergeGuest</c>.
/// </summary>
public static class CartMerge
{
    /// <summary>
    /// El cliente aún no tenía carrito y el del visitante pasa a ser suyo. La existencia pudo bajar desde que el visitante agregó: lo
    /// que ya no alcanza se ajusta a lo que hay y lo que se agotó se retira (cantidad <c>null</c>).
    /// </summary>
    public static IReadOnlyDictionary<int, int?> Adopt(IReadOnlyList<MergeLine> guest, Func<int, int> available) =>
        guest.ToDictionary(line => line.VariantId, line => AdjustedOrNone(line.Quantity, available(line.VariantId)));

    /// <summary>
    /// Los dos carritos tenían líneas. Las cantidades se suman con tope de 99 y de la existencia; la inscripción del cliente prevalece. Nunca
    /// se baja lo que el cliente ya tenía: si su cantidad ya superaba la existencia se conserva y el carrito la marca. Una línea nueva entra
    /// con lo que alcance y, si la variante se agotó, no entra.
    /// </summary>
    public static (IReadOnlyList<MergeLine> Updated, IReadOnlyList<MergeLine> Added) Combine(
        IReadOnlyList<MergeLine> customer, IReadOnlyList<MergeLine> guest, Func<int, int> available)
    {
        var current = customer.ToDictionary(line => line.VariantId);
        List<MergeLine> updated = [];
        List<MergeLine> added = [];
        foreach (var line in guest)
        {
            var stock = available(line.VariantId);
            if (current.TryGetValue(line.VariantId, out var own))
            {
                var summed = Math.Min(own.Quantity + line.Quantity, CartRules.MaximumQuantity);
                var quantity = summed <= stock ? summed : Math.Max(stock, own.Quantity);
                updated.Add(new MergeLine(line.VariantId, quantity, own.Inscription ?? line.Inscription));
            }
            else if (stock >= 1)
            {
                added.Add(new MergeLine(line.VariantId, Math.Min(line.Quantity, stock), line.Inscription));
            }
        }

        return (updated, added);
    }

    private static int? AdjustedOrNone(int quantity, int stock) => stock < 1 ? null : Math.Min(quantity, stock);
}
