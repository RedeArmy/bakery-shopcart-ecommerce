import { config } from '../config/env';

export type ClientErrorKind = 'render' | 'error' | 'unhandledrejection';

/** Un fallo que se repite en bucle no debe convertirse en un bucle de peticiones. */
export const MAX_REPORTS_PER_LOAD = 5;

const sent = new Set<string>();

/**
 * Avisa a la API de un error que la aplicación no pudo tratar (ADR-0049). No lleva credenciales ni la consulta de la dirección, y un fallo
 * del propio aviso se descarta: informar de un error no puede causar otro.
 */
export const reportClientError = (kind: ClientErrorKind, error: unknown): void => {
  const message = error instanceof Error ? `${error.name}: ${error.message}` : String(error);
  if (sent.size >= MAX_REPORTS_PER_LOAD || sent.has(message)) return;
  sent.add(message);
  void fetch(`${config.apiBaseUrl}/platform/client-errors`, {
    method: 'POST',
    headers: { 'content-type': 'application/json' },
    credentials: 'omit',
    keepalive: true,
    body: JSON.stringify({
      kind,
      message: message.slice(0, 300),
      page: window.location.pathname,
      stack: error instanceof Error ? (error.stack ?? '').slice(0, 1500) : '',
    }),
  }).catch(() => undefined);
};

/** Los errores que nadie atrapa: de un manejador de eventos o de una promesa sin `catch`. */
export const watchUncaughtErrors = (): void => {
  window.addEventListener('error', (event) => {
    reportClientError('error', event.error ?? event.message);
  });
  window.addEventListener('unhandledrejection', (event) => {
    reportClientError('unhandledrejection', event.reason);
  });
};
