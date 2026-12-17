import { Router } from 'express';
import { z } from 'zod';
import { requireUser } from '../../../platform/http/authentication.js';
import type { RouteKit } from '../../../platform/http/route-kit.js';
import { positiveInt } from '../../../platform/http/serialise.js';
import { POLICIES } from '../../../platform/rate-limit/rate-limit.js';
import type { UsersRepository } from '../application/users-repository.js';

const idParam = z.object({ id: positiveInt });

export function createUsersRouter(kit: RouteKit, repository: UsersRepository): Router {
  const router = Router();
  const write = kit.rateLimit(POLICIES.authenticatedWrite);
  const administrator = [kit.authenticate, kit.role('Administrator')];

  // La lista de cuentas y las direcciones las sirve el backend .NET: aquí queda el cambio de estado de una cuenta

  router.patch(
    '/admin/users/:id',
    ...administrator,
    write,
    kit.idempotent({ required: true }),
    async (req, res) => {
      const { id } = idParam.parse(req.params);
      const body = z.object({ isActive: z.boolean() }).parse(req.body);
      await repository.setUserStatus(requireUser(req).idUser, id, body.isActive);
      res.json({ idUser: id, isActive: body.isActive });
    },
  );

  return router;
}
