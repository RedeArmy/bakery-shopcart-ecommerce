import type { QueryClient } from '@tanstack/react-query';
import { api, unwrap } from '../../../shared/api';
import { clearGuestToken, peekGuestToken } from '../model/guest-token';

let sending: Promise<boolean> | null = null;
let merging: Promise<void> | null = null;

/**
 * Pide al servidor que entregue el carrito del visitante (el del token) a la cuenta con sesión y olvida el token; devuelve
 * si se entregó. Varias llamadas a la vez comparten la misma petición, y nunca falla hacia afuera: si la fusión no se pudo
 * hacer, el token se conserva para el siguiente intento. No toca la caché: quien va a leer el carrito de la cuenta espera
 * aquí, para no leerlo antes de que tenga los productos.
 */
export function sendVisitorCart(): Promise<boolean> {
  const token = peekGuestToken();
  if (token === null) return Promise.resolve(false);
  sending ??= (async () => {
    try {
      unwrap(await api.POST('/api/v1/cart/merge', { body: { guestToken: token } }));
      clearGuestToken();
      return true;
    } catch {
      return false;
    } finally {
      sending = null;
    }
  })();
  return sending;
}

/**
 * Entrega el carrito del visitante a la cuenta con sesión, sea de invitado o registrada, y descarta el carrito que había en
 * memoria. Varias llamadas a la vez comparten el mismo trabajo, y si la fusión falla el cliente puede seguir comprando.
 */
export function mergeVisitorCart(queryClient: QueryClient): Promise<void> {
  if (peekGuestToken() === null) return Promise.resolve();
  merging ??= (async () => {
    try {
      // El carrito de la cuenta cambió: se descarta lo que había en memoria para que se pida de nuevo
      if (await sendVisitorCart()) await queryClient.invalidateQueries({ queryKey: ['cart'] });
    } finally {
      merging = null;
    }
  })();
  return merging;
}
