import type { Row } from '../../../platform/http/serialise.js';

/** Puerto de lectura de la bitácora de auditoría y de las versiones del sistema. */
export interface AuditRepository {
  systemVersion(): Promise<{ schemaVersion: number; objects: Row[] }>;
  /** Discrepancias actuales de importes e inventario; vacío cuando todo cuadra */
  reconciliation(limit: number): Promise<Row[]>;
}
