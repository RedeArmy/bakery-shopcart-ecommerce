/** Puerto de datos de las cuentas. */
export interface UsersRepository {
  setUserStatus(actor: number, idUser: number, isActive: boolean): Promise<void>;
}
