import { Router } from 'express';
import { z } from 'zod';
import { requireUser } from '../../../platform/http/authentication.js';
import type { RouteKit } from '../../../platform/http/route-kit.js';
import { money, positiveInt } from '../../../platform/http/serialise.js';
import { POLICIES } from '../../../platform/rate-limit/rate-limit.js';
import type { CatalogueRepository } from '../application/catalogue-repository.js';

const idParam = z.object({ id: positiveInt });

const categoryBody = z.object({
  name: z.string().trim().min(1).max(80),
  description: z.string().trim().max(300).nullish(),
  parentId: positiveInt.nullish(),
});

const productBody = z.object({
  categoryId: positiveInt,
  name: z.string().trim().min(1).max(150),
  description: z.string().trim().max(1000).nullish(),
  leadTimeDays: z.number().int().min(0).max(255).default(0),
  /** Versión leída del producto: si cambió mientras se editaba, la edición se rechaza (concurrencia optimista) */
  rowVersion: z
    .string()
    .regex(/^[A-Za-z0-9+/]{11}=$/)
    .nullish(),
});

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

  // Las lecturas (categorías, productos y su búsqueda) las sirve el backend .NET: aquí quedan las escrituras

  router.post('/admin/categories', ...administrator, write, required, async (req, res) => {
    const body = categoryBody.parse(req.body);
    const id = await repository.createCategory(requireUser(req).idUser, {
      name: body.name,
      description: body.description ?? null,
      parentId: body.parentId ?? null,
    });
    res.status(201).json({ idCategory: id });
  });

  router.put('/admin/categories/:id', ...administrator, write, optional, async (req, res) => {
    const { id } = idParam.parse(req.params);
    const body = categoryBody.parse(req.body);
    await repository.updateCategory(requireUser(req).idUser, id, {
      name: body.name,
      description: body.description ?? null,
      parentId: body.parentId ?? null,
    });
    res.json({ idCategory: id });
  });

  router.delete('/admin/categories/:id', ...administrator, write, optional, async (req, res) => {
    const { id } = idParam.parse(req.params);
    await repository.deactivateCategory(requireUser(req).idUser, id);
    res.status(200).json({ idCategory: id, isActive: false });
  });

  router.post('/admin/products', ...administrator, write, required, async (req, res) => {
    const body = productBody.parse(req.body);
    const id = await repository.createProduct(requireUser(req).idUser, {
      categoryId: body.categoryId,
      name: body.name,
      description: body.description ?? null,
      leadTimeDays: body.leadTimeDays,
    });
    res.status(201).json({ idProduct: id });
  });

  router.put('/admin/products/:id', ...administrator, write, optional, async (req, res) => {
    const { id } = idParam.parse(req.params);
    const body = productBody.parse(req.body);
    await repository.updateProduct(
      requireUser(req).idUser,
      id,
      {
        categoryId: body.categoryId,
        name: body.name,
        description: body.description ?? null,
        leadTimeDays: body.leadTimeDays,
      },
      body.rowVersion == null ? null : Buffer.from(body.rowVersion, 'base64'),
    );
    res.json({ idProduct: id });
  });

  router.delete('/admin/products/:id', ...administrator, write, optional, async (req, res) => {
    const { id } = idParam.parse(req.params);
    await repository.deactivateProduct(requireUser(req).idUser, id);
    res.json({ idProduct: id, isActive: false });
  });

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
