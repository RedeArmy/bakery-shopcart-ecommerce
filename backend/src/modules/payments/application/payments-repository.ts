/** Puerto de datos de lo que Express aún escribe: el cierre de los reembolsos. */
export interface PaymentsRepository {
  markRefund(
    actor: number,
    idRefund: number,
    status: 'Processed' | 'Failed',
    externalReference: string | null,
  ): Promise<void>;
}
