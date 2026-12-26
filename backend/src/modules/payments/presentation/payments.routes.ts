import { Router } from 'express';
import { z } from 'zod';
import { requireUser } from '../../../platform/http/authentication.js';
import type { RouteKit } from '../../../platform/http/route-kit.js';
import { positiveInt } from '../../../platform/http/serialise.js';
import { POLICIES } from '../../../platform/rate-limit/rate-limit.js';
import type { PaymentsRepository } from '../application/payments-repository.js';

const idParam = z.object({ id: positiveInt });
const rejectBody = z.object({ reason: z.string().trim().min(1).max(250) });

const refundBody = z.object({
  status: z.enum(['Processed', 'Failed']),
  externalReference: z.string().trim().max(80).nullish(),
});

export function createPaymentsRouter(kit: RouteKit, repository: PaymentsRepository): Router {
  const router = Router();
  const write = kit.rateLimit(POLICIES.authenticatedWrite);
  const staff = [kit.authenticate, kit.role('Operator', 'Administrator')];
  const administrator = [kit.authenticate, kit.role('Administrator')];
  const required = kit.idempotent({ required: true });

  // --- Personal --------------------------------------------------------------------------

  router.post(
    '/admin/payments/:id/approve',
    ...staff,
    kit.rateLimit(POLICIES.review),
    required,
    async (req, res) => {
      const { id } = idParam.parse(req.params);
      res.json({ outcome: await repository.approve(requireUser(req).idUser, id) });
    },
  );

  // El efectivo se cobra en la sucursal: quien atiende confirma que se recibió y el pedido pasa a pagado
  router.post(
    '/admin/payments/:id/confirm-cash',
    ...staff,
    kit.rateLimit(POLICIES.review),
    required,
    async (req, res) => {
      const { id } = idParam.parse(req.params);
      res.json({ outcome: await repository.confirmCash(requireUser(req).idUser, id) });
    },
  );

  router.post(
    '/admin/payments/:id/reject',
    ...staff,
    kit.rateLimit(POLICIES.review),
    required,
    async (req, res) => {
      const { id } = idParam.parse(req.params);
      const body = rejectBody.parse(req.body);
      res.json({ outcome: await repository.reject(requireUser(req).idUser, id, body.reason) });
    },
  );

  // Reembolsos: los abre una cancelación, una devolución o un pago tardío; solo el administrador los cierra. La lista es de .NET
  router.patch('/admin/refunds/:id', ...administrator, write, required, async (req, res) => {
    const { id } = idParam.parse(req.params);
    const body = refundBody.parse(req.body);
    await repository.markRefund(
      requireUser(req).idUser,
      id,
      body.status,
      body.externalReference ?? null,
    );
    res.json({ idRefund: id, status: body.status });
  });

  return router;
}
