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
  reservationMinutes: 15,
  depositReservationHours: 24,
  minDepositHours: 2,
  rejectionGraceHours: 12,
  maxDepositAttempts: 3,
  maxDeliveryDaysAhead: 60,
  maxOpenCashOrders: 2,
  maxCashOrderUnits: 20,
  maxCashDaysAhead: 15,
  maxOrdersPerDay: 0,
  closedWeekdays: [7],
};

describe('the shop settings', () => {
  it('shows the current values, refuses one out of range and saves the change', async () => {
    await signInAs('Administrator');
    installFakeApi({
      'GET /api/v1/admin/shop-settings': json(settings),
      'GET /api/v1/admin/closed-dates': json({ dates: [] }),
      'PUT /api/v1/admin/shop-settings': json({ ...settings, reservationMinutes: 30 }),
    });
    const user = userEvent.setup();
    renderApp('/admin/settings');

    const minutes = await screen.findByLabelText('Minutos para pagar con tarjeta');
    const attempts = screen.getByLabelText('Intentos de depósito');
    await user.clear(attempts);
    await user.type(attempts, '11');
    await user.click(screen.getByRole('button', { name: 'Guardar ajustes' }));
    expect(await screen.findByText('El número está fuera del rango permitido.')).toBeDefined();

    await user.clear(attempts);
    await user.type(attempts, '3');
    await user.clear(minutes);
    await user.type(minutes, '30');
    await user.click(screen.getByRole('button', { name: 'Guardar ajustes' }));

    expect(await screen.findByText('Los ajustes se guardaron.')).toBeDefined();
  });

  it('closes a date, warns about the orders already taken and opens it again', async () => {
    await signInAs('Administrator');
    const closed = { dates: [{ date: '2027-12-25', reason: 'Navidad', orders: 2 }] };
    const api = installFakeApi({
      'GET /api/v1/admin/shop-settings': json(settings),
      'GET /api/v1/admin/closed-dates': json(closed),
      'PUT /api/v1/admin/closed-dates/2027-12-31': json(closed),
      'DELETE /api/v1/admin/closed-dates/2027-12-25': json({ dates: [] }),
    });
    const user = userEvent.setup();
    renderApp('/admin/settings');

    expect(await screen.findByText('Ya hay 2 pedidos para ese día.')).toBeDefined();
    expect(screen.getByLabelText('Domingo')).toHaveProperty('checked', true);
    await user.type(screen.getByLabelText('Fecha'), '2027-12-31');
    await user.click(screen.getByRole('button', { name: 'Cerrar fecha' }));
    await user.click(screen.getByRole('button', { name: 'Volver a abrir 2027-12-25' }));

    expect(api.calls.find((call) => call.path.endsWith('2027-12-31'))?.body).toEqual({
      reason: null,
    });
    expect(api.calls.some((call) => call.method === 'DELETE')).toBe(true);
  });
});
