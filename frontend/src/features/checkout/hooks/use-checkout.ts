import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { TERMS_VERSION } from '../../../shared/legal/version';
import { useRef } from 'react';
import { ApiError, api, unwrap } from '../../../shared/api';
import type { components } from '../../../shared/api/generated/schema';
import { useSession } from '../../../shared/auth';
import type { AddressValues } from '../model/schemas';

export type Address = components['schemas']['Address'];
export type PaymentMethodsView = components['schemas']['PaymentMethodsView'];
export type MethodOffer = components['schemas']['MethodOffer'];

// Estos 4xx no dicen cómo terminó el intento: el primero puede seguir en proceso o haber creado algo, así que la llave se
// conserva. 401 y 429 se contestan antes de mirar la llave
const UNSETTLED_STATUS = new Set([401, 408, 429]);
const UNSETTLED_CODES = new Set(['REQUEST_IN_PROGRESS', 'IDEMPOTENCY_KEY_REUSED']);

// El servidor guarda cada rechazo junto a la llave: repetirla devolvería lo mismo, o 422 si los datos cambiaron
const isRejection = (error: unknown) =>
  error instanceof ApiError &&
  error.status >= 400 &&
  error.status < 500 &&
  !UNSETTLED_STATUS.has(error.status) &&
  !UNSETTLED_CODES.has(error.code);

/**
 * Una llave de idempotencia por intento: la función devuelta envía la solicitud con ella. Si no se sabe cómo terminó (sin red,
 * un 5xx o la misma solicitud todavía en proceso) se conserva, así reintentar no crea dos reservas ni dos pedidos. Cuando se
 * logra, o el servidor la rechaza, se renueva, porque lo siguiente es otro intento.
 */
export function useIdempotencyKey() {
  const key = useRef(crypto.randomUUID());
  return async <T>(send: (key: string) => Promise<T>): Promise<T> => {
    const sent = key.current;
    // Un envío que contesta tarde no cambia la llave de un intento posterior
    const renew = () => {
      if (key.current === sent) key.current = crypto.randomUUID();
    };
    try {
      const result = await send(sent);
      renew();
      return result;
    } catch (error) {
      if (isRejection(error)) renew();
      throw error;
    }
  };
}

/** Las direcciones del cliente (o del invitado). La clave lleva la cuenta: nunca se ven las de otra sesión. */
export function useAddresses() {
  const { user } = useSession();
  return useQuery({
    queryKey: ['addresses', user?.idUser ?? null],
    enabled: user !== null,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/v1/addresses', { signal })),
  });
}

/** Agrega una dirección y devuelve su identificador; la lista se pide de nuevo. */
export function useCreateAddress() {
  const queryClient = useQueryClient();
  const withKey = useIdempotencyKey();
  return useMutation({
    mutationFn: (values: AddressValues) =>
      withKey(async (key) => {
        const created = unwrap(
          await api.POST('/api/v1/addresses', {
            params: { header: { 'Idempotency-Key': key } },
            body: {
              label: values.label,
              recipient: values.recipient,
              phone: values.phone,
              line1: values.line1,
              line2: values.line2 === '' ? null : values.line2,
              municipality: values.municipality,
              department: values.department,
              reference: values.reference === '' ? null : values.reference,
            },
          }),
        );
        return created.idAddress;
      }),
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: ['addresses'] });
    },
  });
}

/**
 * Lo que ofrece el pago: la fecha estimada de entrega o recogida (la define el servidor según los productos del carrito, el
 * cliente no la elige), si el depósito alcanza y qué cuentas hay. Se pide de nuevo al cambiar el carrito.
 */
export function usePaymentMethods(cartSignature: string, fulfilment: 'Delivery' | 'Pickup') {
  const { user } = useSession();
  return useQuery({
    // Lo que se ofrece depende de cómo se recibe el pedido (el efectivo solo para recogidas)
    queryKey: ['payment-methods', user?.idUser ?? null, cartSignature, fulfilment],
    enabled: user !== null,
    staleTime: 0,
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/v1/checkout/payment-methods', {
          params: { query: { fulfilment } },
          signal,
        }),
      ),
  });
}

/** Reserva las existencias del carrito por 15 minutos. */
export function useReserveCart() {
  const withKey = useIdempotencyKey();
  return useMutation({
    mutationFn: () =>
      withKey(async (key) => {
        const reservation = unwrap(
          await api.POST('/api/v1/checkout/start', {
            params: { header: { 'Idempotency-Key': key } },
          }),
        );
        return reservation;
      }),
  });
}

/** Cómo se recibe el pedido: en una dirección del cliente o recogiéndolo en una sucursal. */
export type Fulfilment =
  { type: 'Delivery'; idAddress: number; notes?: string } | { type: 'Pickup'; idBranch: number };

const deliveryNotesOf = (fulfilment: Fulfilment): string | null => {
  if (fulfilment.type !== 'Delivery') return null;
  const notes = fulfilment.notes?.trim() ?? '';
  return notes === '' ? null : notes;
};

export interface ConfirmInput {
  idReservation: number;
  idPaymentMethod: number;
  fulfilment: Fulfilment;
}

/** Crea el pedido a pagar por depósito. Un reintento con la misma llave devuelve el mismo pedido. */
export function useConfirmOrder() {
  const queryClient = useQueryClient();
  const withKey = useIdempotencyKey();
  return useMutation({
    mutationFn: (input: ConfirmInput) =>
      withKey(async (key) => {
        const order = unwrap(
          await api.POST('/api/v1/checkout/confirm', {
            params: { header: { 'Idempotency-Key': key } },
            // La fecha no se envía: la define el sistema
            body: {
              idReservation: input.idReservation,
              idPaymentMethod: input.idPaymentMethod,
              // Sin marcar la casilla no se puede confirmar
              termsVersion: TERMS_VERSION,
              fulfilmentType: input.fulfilment.type,
              idAddress: input.fulfilment.type === 'Delivery' ? input.fulfilment.idAddress : null,
              idBranch: input.fulfilment.type === 'Pickup' ? input.fulfilment.idBranch : null,
              // Las notas son instrucciones para quien entrega: solo viajan con una entrega y solo si hay algo escrito
              deliveryNotes: deliveryNotesOf(input.fulfilment),
            },
          }),
        );
        return order;
      }),
    // El carrito se convirtió en pedido: lo que había en memoria ya no es de nadie
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: ['cart'] });
    },
    // Un rechazo puede deberse a que lo que se ofrece cambió mientras se compraba (p. ej. ya no hay cuenta donde depositar)
    onError: async () => {
      await queryClient.invalidateQueries({ queryKey: ['payment-methods'] });
    },
  });
}
