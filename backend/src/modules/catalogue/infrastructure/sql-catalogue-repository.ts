import sql from 'mssql';
import type { ProcedureExecutor } from '../../../platform/db/execute-procedure.js';
import type { CatalogueRepository, VariantInput } from '../application/catalogue-repository.js';

/** Adaptador SQL del catálogo: solo llama a SP_Variants_*, con parámetros tipados. */
const attributesJson = (attributes: VariantInput['attributes']): string | null =>
  attributes === null ? null : JSON.stringify(attributes);

export function createSqlCatalogueRepository(execute: ProcedureExecutor): CatalogueRepository {
  return {
    async createVariant(
      actor: number,
      productId: number,
      input: VariantInput & { price: string; unitsPerPack: number; stockVariantId: number | null },
    ): Promise<number> {
      const result = await execute(
        'dbo.SP_Variants_Create',
        [
          { name: 'IDActor', type: sql.Int, value: actor },
          { name: 'IDProduct', type: sql.Int, value: productId },
          { name: 'SKU', type: sql.NVarChar(40), value: input.sku },
          { name: 'Price', type: sql.Decimal(18, 2), value: input.price },
          {
            name: 'Attributes',
            type: sql.NVarChar(sql.MAX),
            value: attributesJson(input.attributes),
          },
          { name: 'UnitsPerPack', type: sql.Int, value: input.unitsPerPack },
          { name: 'IDStockVariant', type: sql.Int, value: input.stockVariantId },
        ],
        [{ name: 'IDVariant', type: sql.Int }],
      );
      return result.output['IDVariant'] as number;
    },

    async updateVariant(
      actor: number,
      id: number,
      input: VariantInput & { isActive: boolean },
    ): Promise<void> {
      await execute('dbo.SP_Variants_Update', [
        { name: 'IDActor', type: sql.Int, value: actor },
        { name: 'IDVariant', type: sql.Int, value: id },
        { name: 'SKU', type: sql.NVarChar(40), value: input.sku },
        { name: 'IsActive', type: sql.Bit, value: input.isActive },
        {
          name: 'Attributes',
          type: sql.NVarChar(sql.MAX),
          value: attributesJson(input.attributes),
        },
      ]);
    },

    async changePrice(actor: number, id: number, newPrice: string): Promise<void> {
      await execute('dbo.SP_Variants_ChangePrice', [
        { name: 'IDActor', type: sql.Int, value: actor },
        { name: 'IDVariant', type: sql.Int, value: id },
        { name: 'NewPrice', type: sql.Decimal(18, 2), value: newPrice },
      ]);
    },
  };
}
