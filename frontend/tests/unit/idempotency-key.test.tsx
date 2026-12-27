// cspell:disable
import { cleanup, renderHook, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { useIdempotencyKey } from '../../src/features/checkout/hooks/use-checkout';
import { ApiError } from '../../src/shared/api';
import '../../src/shared/i18n';
import { apiError, installFakeApi, json } from './support/fake-api';
import { renderApp, resetSession, signInAs } from './support/render';

beforeEach(async () => {
  await resetSession();
});

afterEach(async () => {
  cleanup();
  await resetSession();
  vi.unstubAllGlobals();
});

const rejection = (status: number, code: string) => new ApiError(status, code, code);

/** Envía una vez con la llave vigente y devuelve cuál fue; con `failure` el envío falla así. */
function setup() {
  const { result } = renderHook(() => useIdempotencyKey());
  return async (failure?: Error) => {
    let used = '';
    const attempt = result.current((key) => {
      used = key;
      return failure === undefined ? Promise.resolve() : Promise.reject(failure);
    });
    if (failure === undefined) await attempt;
    else await expect(attempt).rejects.toBe(failure);
    return used;
  };
}

describe('useIdempotencyKey', () => {
  it('uses a new key after a success', async () => {
    const send = setup();
    const first = await send();
    expect(await send()).not.toBe(first);
  });

  it.each([
    [400, 'VALIDATION_ERROR'],
    [403, 'FORBIDDEN'],
    [404, 'NOT_FOUND'],
    [409, 'INSUFFICIENT_STOCK'],
    [422, 'VALIDATION_ERROR'],
  ])('uses a new key after the server rejects the attempt with %i %s', async (status, code) => {
    const send = setup();
    const first = await send(rejection(status, code));
    expect(await send()).not.toBe(first);
  });

  it.each([
    ['there is no network', new TypeError('Failed to fetch')],
    ['the server fails', rejection(500, 'INTERNAL_ERROR')],
    ['the provider fails', rejection(502, 'PAYMENT_PROVIDER_UNAVAILABLE')],
    ['the same request is still being processed', rejection(409, 'REQUEST_IN_PROGRESS')],
    ['the key belongs to an earlier request', rejection(422, 'IDEMPOTENCY_KEY_REUSED')],
    ['the session expired', rejection(401, 'UNAUTHENTICATED')],
    ['there are too many requests', rejection(429, 'RATE_LIMITED')],
    ['the request times out', rejection(408, 'UNEXPECTED')],
  ])('keeps the key when %s', async (_case, failure) => {
    const send = setup();
    const first = await send(failure);
    expect(await send()).toBe(first);
  });

  it('does not replace a newer key when an older attempt answers late', async () => {
    const { result } = renderHook(() => useIdempotencyKey());
    const keys: string[] = [];
    let rejectLate: (reason: Error) => void = () => undefined;
    const late = result.current(
      (key) =>
        new Promise<void>((_resolve, reject) => {
          keys.push(key);
          rejectLate = reject;
        }),
    );
    const record = (key: string) => {
      keys.push(key);
      return Promise.reject(new TypeError('Failed to fetch'));
    };
    await result.current((key) => {
      keys.push(key);
      return Promise.resolve();
    });
    await expect(result.current(record)).rejects.toBeInstanceOf(TypeError);
    rejectLate(rejection(409, 'BRANCH_NAME_IN_USE'));
    await expect(late).rejects.toBeInstanceOf(ApiError);
    await expect(result.current(record)).rejects.toBeInstanceOf(TypeError);

    expect(keys[3]).toBe(keys[2]);
  });
});

describe('sending a form again', () => {
  const submitTwice = async (first: Response) => {
    await signInAs('Administrator');
    const user = userEvent.setup();
    let attempts = 0;
    const { calls } = installFakeApi({
      'GET /api/v1/admin/branches': json([]),
      'POST /api/v1/admin/branches': () => {
        attempts += 1;
        return attempts === 1 ? first : json({ idBranch: 7 }, { status: 201 });
      },
    });
    renderApp('/admin/branches');

    await user.click(
      (await screen.findAllByRole('button', { name: 'Agregar sucursal' }))[0] as HTMLElement,
    );
    await user.type(await screen.findByLabelText('Nombre de la sucursal'), 'Norte');
    await user.type(screen.getByLabelText('Municipio'), 'Mixco');
    await user.type(screen.getByLabelText('Departamento'), 'Guatemala');
    await user.type(screen.getByLabelText('Dirección'), 'Calzada Roosevelt 5-10');
    await user.click(screen.getByRole('button', { name: 'Crear sucursal' }));
    await screen.findByRole('alert');
    await user.type(screen.getByLabelText('Nombre de la sucursal'), ' 2');
    await user.click(screen.getByRole('button', { name: 'Crear sucursal' }));

    await vi.waitFor(() => {
      expect(calls.filter((call) => call.method === 'POST')).toHaveLength(2);
    });
    return calls
      .filter((call) => call.method === 'POST')
      .map((call) => call.headers.get('Idempotency-Key'));
  };

  it('sends a corrected form with a new key after a rejection', async () => {
    const [first, second] = await submitTwice(apiError(409, 'BRANCH_NAME_IN_USE'));
    expect(second).not.toBe(first);
  });

  it('keeps the key while the first request may still be in progress', async () => {
    const [first, second] = await submitTwice(apiError(409, 'REQUEST_IN_PROGRESS'));
    expect(second).toBe(first);
  });
});
