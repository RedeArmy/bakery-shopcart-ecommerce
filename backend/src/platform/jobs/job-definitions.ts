import type { JobDefinition } from './job-runner.js';

/** Puerto de los trabajos: cada método devuelve lo que hizo. Los que cambian la base de datos toman su propio bloqueo. */
export interface JobsPort {
  purgeExpired(): Promise<{
    outcome: 'Ran' | 'Skipped';
    purgedIdempotency: number;
    purgedRefreshTokens: number;
    purgedWebhooks: number;
    purgedGuestCarts: number;
    purgedReservations: number;
    purgedDdlHistory: number;
  }>;
  reconcile(): Promise<{
    outcome: 'Ran' | 'Skipped';
    amountDiscrepancies: number;
    inventoryDiscrepancies: number;
  }>;
  /** Archivos de comprobantes sin pago que los respalde. Repetirlo en dos instancias no hace daño: borrar dos veces no falla. */
  sweepOrphanProofs(): Promise<{
    outcome: 'Ran';
    orphanFiles: number;
    removedFiles: number;
    alert?: string;
  }>;
}

export interface JobsConfig {
  purgeEveryHours: number;
  reconcileEveryHours: number;
}

const SECOND = 1000;
const HOUR = 3600 * SECOND;

/**
 * Los trabajos de la Fase 1 que siguen en Express (docs/architecture/03-backend-lld.md): el vencimiento corre en .NET. Los de tarjeta (conciliar, sondear la pasarela)
 * llegan con la Fase 2.
 */
export function buildJobs(port: JobsPort, config: JobsConfig): JobDefinition[] {
  return [
    {
      name: 'purgeExpired',
      intervalMs: config.purgeEveryHours * HOUR,
      startDelayMs: 30 * SECOND,
      run: async () => {
        const result = await port.purgeExpired();
        const { outcome, ...counts } = result;
        return { outcome, counts };
      },
    },
    {
      // Los importes y el inventario deben cuadrar siempre: cualquier fila es una alerta, no un dato más
      name: 'reconcileAmounts',
      intervalMs: config.reconcileEveryHours * HOUR,
      startDelayMs: 60 * SECOND,
      run: async () => {
        const result = await port.reconcile();
        const total = result.amountDiscrepancies + result.inventoryDiscrepancies;
        return {
          outcome: result.outcome,
          counts: {
            amountDiscrepancies: result.amountDiscrepancies,
            inventoryDiscrepancies: result.inventoryDiscrepancies,
          },
          ...(total > 0
            ? {
                alert:
                  'Reconciliation found discrepancies; see the audit log and /admin/system/reconciliation',
              }
            : {}),
        };
      },
    },
    {
      // Un comprobante guardado cuyo registro nunca llegó a la base de datos no le sirve a nadie y guarda datos bancarios
      name: 'sweepOrphanProofs',
      intervalMs: config.purgeEveryHours * HOUR,
      startDelayMs: 90 * SECOND,
      run: async () => {
        const { outcome, alert, ...counts } = await port.sweepOrphanProofs();
        return { outcome, counts, ...(alert === undefined ? {} : { alert }) };
      },
    },
  ];
}
