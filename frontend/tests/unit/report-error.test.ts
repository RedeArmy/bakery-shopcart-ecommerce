import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

const requests: { url: string; body: Record<string, string> }[] = [];

/** El módulo lleva la cuenta de lo enviado: cada caso parte de uno nuevo. */
const load = async () => {
  vi.resetModules();
  return import('../../src/shared/lib/report-error');
};

beforeEach(() => {
  requests.length = 0;
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    requests.push({ url, body: JSON.parse(init.body as string) as Record<string, string> });
    return Promise.reject(new Error('offline'));
  });
});

afterEach(() => vi.unstubAllGlobals());

describe('reportClientError', () => {
  it('sends the message, the path without its query and the stack', async () => {
    window.history.replaceState(null, '', '/orders/7?token=secret');
    const { reportClientError } = await load();

    reportClientError('render', new TypeError('boom'));

    expect(requests).toHaveLength(1);
    expect(requests[0]?.url).toBe('/api/v1/platform/client-errors');
    expect(requests[0]?.body).toMatchObject({
      kind: 'render',
      message: 'TypeError: boom',
      page: '/orders/7',
    });
    expect(requests[0]?.body['stack']).toContain('boom');
  });

  it('sends a repeated error once and stops after the limit of a page load', async () => {
    const { reportClientError, MAX_REPORTS_PER_LOAD } = await load();

    reportClientError('error', 'same');
    reportClientError('error', 'same');
    for (let index = 0; index < 20; index += 1) reportClientError('error', `error ${index}`);

    expect(requests).toHaveLength(MAX_REPORTS_PER_LOAD);
  });

  it('reports what nobody catches', async () => {
    const { watchUncaughtErrors } = await load();
    watchUncaughtErrors();

    window.dispatchEvent(new ErrorEvent('error', { message: 'from a handler' }));
    window.dispatchEvent(
      Object.assign(new Event('unhandledrejection'), { reason: new Error('from a promise') }),
    );

    expect(requests.map((request) => request.body['kind'])).toEqual([
      'error',
      'unhandledrejection',
    ]);
  });
});
