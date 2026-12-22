import { Router } from 'express';
import { z } from 'zod';
import { requireUser } from '../../../platform/http/authentication.js';
import type { RouteKit } from '../../../platform/http/route-kit.js';
import { positiveInt } from '../../../platform/http/serialise.js';
import { POLICIES } from '../../../platform/rate-limit/rate-limit.js';
import type { OrdersRepository } from '../application/orders-repository.js';

const idParam = z.object({ id: positiveInt });
// El personal avanza el pedido por nombre; los números de estado son un detalle de la base de datos
const STATUS_IDS = { InPreparation: 3, Dispatched: 4, Delivered: 5 } as const;
const statusBody = z.object({
  status: z.enum(['InPreparation', 'Dispatched', 'Delivered']),
  comment: z.string().trim().max(250).nullish(),
});

const returnBody = z.object({
  reason: z.string().trim().min(1).max(250),
  lines: z
    .array(z.object({ idOrderLine: positiveInt, quantity: z.number().int().min(1).max(10_000) }))
    .min(1)
    .max(100),
});
const cancelBody = z.object({ reason: z.string().trim().min(1).max(250).nullish() }).default({});

export function createOrdersRouter(kit: RouteKit, repository: OrdersRepository): Router {
  const router = Router();
  const write = kit.rateLimit(POLICIES.authenticatedWrite);
  const staff = [kit.authenticate, kit.role('Operator', 'Administrator')];
  const required = kit.idempotent({ required: true });

  // Las lecturas de pedidos las sirve el backend .NET; aquí quedan las escrituras, que responden con el pedido actualizado

  // Cancelan el cliente (su pedido) y el personal (cualquiera): el procedimiento distingue por el rol del actor
  router.post('/orders/:id/cancel', kit.authenticate, write, required, async (req, res) => {
    const user = requireUser(req);
    const { id } = idParam.parse(req.params);
    const body = cancelBody.parse(req.body);
    const reason =
      body.reason ??
      (user.role === 'Customer' ? 'Cancelled by the customer' : 'Cancelled by staff');
    await repository.cancel(user.idUser, id, reason);
    res.json(await repository.detail(user.idUser, user.role !== 'Customer', id));
  });

  // --- Personal --------------------------------------------------------------------------

  router.patch('/admin/orders/:id/status', ...staff, write, required, async (req, res) => {
    const { id } = idParam.parse(req.params);
    const body = statusBody.parse(req.body);
    await repository.changeStatus(
      requireUser(req).idUser,
      id,
      STATUS_IDS[body.status],
      body.comment ?? null,
    );
    res.json(await repository.detail(requireUser(req).idUser, true, id));
  });

  router.post('/admin/orders/:id/returns', ...staff, write, required, async (req, res) => {
    const { id } = idParam.parse(req.params);
    const body = returnBody.parse(req.body);
    const registered = await repository.registerReturn(
      requireUser(req).idUser,
      id,
      body.reason,
      body.lines,
    );
    res.status(201).json(registered);
  });

  return router;
}
