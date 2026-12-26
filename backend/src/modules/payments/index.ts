// Superficie pública del módulo payments: ningún otro módulo puede importar nada más que este archivo
import type { Router } from 'express';
import type { RouteKit } from '../../platform/http/route-kit.js';
import { createSqlPaymentsRepository } from './infrastructure/sql-payments-repository.js';
import { createPaymentsRouter } from './presentation/payments.routes.js';

export { createPaymentsRouter } from './presentation/payments.routes.js';
export type { PaymentsRepository } from './application/payments-repository.js';

/** Lo que Express aún sirve de los pagos: la revisión del personal, el efectivo y el cierre de reembolsos. */
export function createPaymentsModule(kit: RouteKit): { router: Router } {
  return { router: createPaymentsRouter(kit, createSqlPaymentsRepository(kit.execute)) };
}
