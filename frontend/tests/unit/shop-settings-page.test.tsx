// cspell:disable
import { cleanup, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../src/shared/i18n';
import { installFakeApi, json } from './support/fake-api';
import { renderApp, resetSession, signInAs } from './support/render';

beforeEach(async () => {
  await resetSession();
});

afterEach(async () => {
  cleanup();
  await resetSession();
  vi.unstubAllGlobals();
});

const settings = {
  shippingCost: '25.00',
  freeShippingFrom: '300.00',
  reservationMinutes: 15,
  depositReservationHours: 24,
  minDepositHours: 2,
  rejectionGraceHours: 12,
  maxDepositAttempts: 3,
  maxDeliveryDaysAhead: 60,
  maxOpenCashOrders: 2,
};

describe('the shop settings', () => {
  it('shows the current values, refuses one out of range and saves the change', async () => {
    await signInAs('Administrator');
    installFakeApi({
      'GET /api/v1/admin/shop-settings': json(settings),
      'PUT /api/v1/admin/shop-settings': json({ ...settings, shippingCost: '30.00' }),
    });
    const user = userEvent.setup();
    renderApp('/admin/settings');

    const shipping = await screen.findByLabelText('Costo de envío');
    const attempts = screen.getByLabelText('Intentos de depósito');
    await user.clear(attempts);
    await user.type(attempts, '11');
    await user.click(screen.getByRole('button', { name: 'Guardar ajustes' }));
    expect(await screen.findByText('El número está fuera del rango permitido.')).toBeDefined();

    await user.clear(attempts);
    await user.type(attempts, '3');
    await user.clear(shipping);
    await user.type(shipping, '30.00');
    await user.click(screen.getByRole('button', { name: 'Guardar ajustes' }));

    expect(await screen.findByText('Los ajustes se guardaron.')).toBeDefined();
  });
});
