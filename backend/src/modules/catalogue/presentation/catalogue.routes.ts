import { Router } from 'express';
import { z } from 'zod';
import { requireUser } from '../../../platform/http/authentication.js';
import type { RouteKit } from '../../../platform/http/route-kit.js';
import { money, positiveInt } from '../../../platform/http/serialise.js';
import { POLICIES } from '../../../platform/rate-limit/rate-limit.js';
import type { CatalogueRepository } from '../application/catalogue-repository.js';

const idParam = z.object({ id: positiveInt });

const attributes = z
  .array(
    z.object({ name: z.string().trim().min(1).max(40), value: z.string().trim().min(1).max(60) }),
  )
  .max(20)
  .nullish();

const variantCreateBody = z.object({
  productId: positiveInt,
  sku: z.string().trim().min(1).max(40),
  price: money,
  attributes,
  // Unidades que trae el empaque (1 una pieza, 6 una bolsa de 6, 12 una docena) y la variante del mismo producto que guarda la
  // existencia compartida; sin ella, la variante guarda la suya
  unitsPerPack: z.number().int().min(1).max(1000).default(1),
  stockVariantId: positiveInt.nullish(),
});
const variantUpdateBody = z.object({
  sku: z.string().trim().min(1).max(40),
  isActive: z.boolean(),
  attributes,
});

export function createCatalogueRouter(kit: RouteKit, repository: CatalogueRepository): Router {
  const router = Router();
  const write = kit.rateLimit(POLICIES.authenticatedWrite);
  const administrator = [kit.authenticate, kit.role('Administrator')];
  const required = kit.idempotent({ required: true });
  const optional = kit.idempotent({ required: false });

  // Las categorías y los productos son del backend .NET: aquí quedan las escrituras de las variantes

  router.post('/admin/variants', ...administrator, write, required, async (req, res) => {
    const body = variantCreateBody.parse(req.body);
    const id = await repository.createVariant(requireUser(req).idUser, body.productId, {
      sku: body.sku,
      price: body.price,
      attributes: body.attributes ?? null,
      unitsPerPack: body.unitsPerPack,
      stockVariantId: body.stockVariantId ?? null,
    });
    res.status(201).json({ idVariant: id });
  });

  router.put('/admin/variants/:id', ...administrator, write, optional, async (req, res) => {
    const { id } = idParam.parse(req.params);
    const body = variantUpdateBody.parse(req.body);
    await repository.updateVariant(requireUser(req).idUser, id, {
      sku: body.sku,
      isActive: body.isActive,
      attributes: body.attributes ?? null,
    });
    res.json({ idVariant: id });
  });

  router.patch('/admin/variants/:id/price', ...administrator, write, required, async (req, res) => {
    const { id } = idParam.parse(req.params);
    const body = z.object({ price: money }).parse(req.body);
    await repository.changePrice(requireUser(req).idUser, id, body.price);
    res.json({ idVariant: id, price: body.price });
  });

  return router;
}
