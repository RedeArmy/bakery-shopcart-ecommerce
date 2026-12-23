import { Router } from 'express';
import { z } from 'zod';
import { requireUser } from '../../../platform/http/authentication.js';
import type { RouteKit } from '../../../platform/http/route-kit.js';
import { positiveInt } from '../../../platform/http/serialise.js';
import { POLICIES } from '../../../platform/rate-limit/rate-limit.js';
import type { OrdersRepository } from '../application/orders-repository.js';

const idParam = z.object({ id: positiveInt });
const returnBody = z.object({
  reason: z.string().trim().min(1).max(250),
  lines: z
    .array(z.object({ idOrderLine: positiveInt, quantity: z.number().int().min(1).max(10_000) }))
    .min(1)
    .max(100),
});
export function createOrdersRouter(kit: RouteKit, repository: OrdersRepository): Router {
  const router = Router();
  const write = kit.rateLimit(POLICIES.authenticatedWrite);
  const staff = [kit.authenticate, kit.role('Operator', 'Administrator')];
  const required = kit.idempotent({ required: true });

  // Ver, cambiar de estado y cancelar pedidos lo sirve el backend .NET; aquí solo quedan las devoluciones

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
