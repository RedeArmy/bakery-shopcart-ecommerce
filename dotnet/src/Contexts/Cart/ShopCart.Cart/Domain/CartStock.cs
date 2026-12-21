namespace ShopCart.Cart.Domain;

/// <summary>
/// La existencia de una variante vista desde un carrito. Las variantes de un producto comparten una existencia medida en unidades
/// (ADR-0031); lo que se pide son paquetes de <see cref="UnitsPerPack"/> unidades.
/// </summary>
/// <param name="FreeUnits">Unidades que nadie ha apartado: lo que hay menos lo apartado.</param>
/// <param name="OwnReservedUnits">Unidades que la reserva vigente de este mismo carrito ya aparta de esa existencia.</param>
public sealed record CartStock(int FreeUnits, int OwnReservedUnits, int UnitsPerPack)
{
    /// <summary>
    /// Paquetes que el carrito puede pedir, hacia abajo: 50 unidades dan 8 bolsas de 6. Suma lo que su propia reserva ya aparta, para
    /// que quien reservó 3 de 3 pueda repetir la misma cantidad. Puede ser negativa si la existencia bajó.
    /// </summary>
    public int Available => (int)Math.Floor((FreeUnits + OwnReservedUnits) / (double)UnitsPerPack);
}
