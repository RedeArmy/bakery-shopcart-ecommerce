import type { JobDefinition } from './job-runner.js';

/** Puerto de los trabajos: cada método devuelve lo que hizo. Los que cambian la base de datos toman su propio bloqueo. */
export interface JobsPort {
  reconcile(): Promise<{
    outcome: 'Ran' | 'Skipped';
    amountDiscrepancies: number;
    inventoryDiscrepancies: number;
  }>;
}

export interface JobsConfig {
  reconcileEveryHours: number;
}

const SECOND = 1000;
const HOUR = 3600 * SECOND;

/**
 * El trabajo que sigue en Express: la conciliación de importes e inventario. El vencimiento, la purga y la limpieza de comprobantes
 * corren en .NET (docs/architecture/03-backend-lld.md).
 */
export function buildJobs(port: JobsPort, config: JobsConfig): JobDefinition[] {
  return [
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
  ];
}
