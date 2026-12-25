import type { PaymentsRepositoryPort } from './payments-service.js';

/** Puerto de datos completo de las escrituras de los pagos por depósito, el efectivo y los reembolsos. */
export interface PaymentsRepository extends PaymentsRepositoryPort {
  createAttempt(
    userId: number,
    idOrder: number,
    storedKey: string,
    idBankAccount: number | null,
  ): Promise<{ idPayment: number; expiresAt: string }>;
  /** Resultados esperados en el texto devuelto (Approved, AlreadyApproved, Orphan, RejectedAmountMismatch); el 422 es para lo inválido. */
  approve(actor: number, idPayment: number): Promise<string>;
  /** Un operador confirma el cobro en efectivo en sucursal: Approved, AlreadyApproved u Orphan. */
  confirmCash(actor: number, idPayment: number): Promise<string>;
  /** Rejected, RejectedOrderCancelled (se agotaron los intentos) o AlreadyRejected. */
  reject(actor: number, idPayment: number, reason: string): Promise<string>;
  markRefund(
    actor: number,
    idRefund: number,
    status: 'Processed' | 'Failed',
    externalReference: string | null,
  ): Promise<void>;
}
