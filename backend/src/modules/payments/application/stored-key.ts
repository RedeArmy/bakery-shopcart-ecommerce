import { createHash } from 'node:crypto';

/**
 * La llave que llega es de quien la envía, pero la columna de la base de datos es única para todos: se mezcla con el IDUser
 * y se resume, de modo que dos personas con la misma llave no chocan y una llave nunca revela la cuenta. El backend .NET la
 * calcula igual al crear el pedido.
 */
export function storedKeyOf(userId: number, key: string): string {
  return createHash('sha256').update(`${userId}:${key}`).digest('hex');
}
