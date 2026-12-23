export interface ReturnLineInput {
  idOrderLine: number;
  quantity: number;
}

/** Puerto de datos de los pedidos: la pertenencia se comprueba dentro de cada procedimiento con el actor del token. */
export interface OrdersRepository {
  registerReturn(
    actor: number,
    idOrder: number,
    reason: string,
    lines: readonly ReturnLineInput[],
  ): Promise<{ idReturn: number; idRefund: number; refundAmount: string }>;
}
