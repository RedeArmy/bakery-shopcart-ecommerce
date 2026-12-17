export interface VariantInput {
  sku: string;
  attributes: { name: string; value: string }[] | null;
}

/** Puerto de datos del catálogo; el adaptador SQL llama a SP_Variants_*; el resto del catálogo es del backend .NET. */
export interface CatalogueRepository {
  createVariant(
    actor: number,
    productId: number,
    input: VariantInput & { price: string; unitsPerPack: number; stockVariantId: number | null },
  ): Promise<number>;
  updateVariant(
    actor: number,
    id: number,
    input: VariantInput & { isActive: boolean },
  ): Promise<void>;
  changePrice(actor: number, id: number, newPrice: string): Promise<void>;
}
