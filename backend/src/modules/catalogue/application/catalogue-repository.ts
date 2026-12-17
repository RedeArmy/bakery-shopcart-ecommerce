export interface ProductInput {
  categoryId: number;
  name: string;
  description: string | null;
  leadTimeDays: number;
}

export interface VariantInput {
  sku: string;
  attributes: { name: string; value: string }[] | null;
}

/** Puerto de datos del catálogo; el adaptador SQL llama a las escrituras de SP_Products_* y SP_Variants_*; las lecturas son del backend .NET. */
export interface CatalogueRepository {
  createProduct(actor: number, input: ProductInput): Promise<number>;
  updateProduct(
    actor: number,
    id: number,
    input: ProductInput,
    rowVersion: Buffer | null,
  ): Promise<void>;
  deactivateProduct(actor: number, id: number): Promise<void>;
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
