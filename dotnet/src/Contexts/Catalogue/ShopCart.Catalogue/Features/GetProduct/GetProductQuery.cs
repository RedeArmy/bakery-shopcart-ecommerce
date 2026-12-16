namespace ShopCart.Catalogue.Features.GetProduct;

/// <param name="IncludeInactive">Para la administración: el producto y sus variantes se devuelven aunque estén desactivados.</param>
public sealed record GetProductQuery(int ProductId, bool IncludeInactive = false);
