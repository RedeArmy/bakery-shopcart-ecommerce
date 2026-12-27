// cspell:disable
import { cleanup, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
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

const account = (extra = {}) => ({
  idBankAccount: 7,
  bankName: 'Banco Uno',
  accountType: 'Checking',
  accountNumber: '001-234',
  holderName: 'Pastelería',
  currency: 'GTQ',
  instructions: null,
  isActive: true,
  ...extra,
});

const LIST = 'GET /api/v1/admin/bank-accounts';

const open = async (accounts: object[], routes = {}) => {
  await signInAs('Administrator');
  const fake = installFakeApi({ [LIST]: json(accounts), ...routes });
  renderApp('/admin/bank-accounts');
  return { ...fake, user: userEvent.setup() };
};

describe('the bank accounts administration', () => {
  it('lists the accounts and warns when none of them is active', async () => {
    await open([account({ isActive: false })]);

    expect(await screen.findByRole('heading', { name: 'Banco Uno' })).toBeDefined();
    expect(screen.getByText('Monetaria · 001-234')).toBeDefined();
    expect(screen.getByText(/No hay ninguna cuenta activa/)).toBeDefined();
    expect(screen.getByRole('button', { name: 'Reactivar' })).toBeDefined();
    expect(screen.queryByRole('button', { name: 'Quitar' })).toBeNull();
  });

  it('asks for the data of the account and creates it', async () => {
    const { user, calls } = await open([], {
      'POST /api/v1/admin/bank-accounts': json({ idBankAccount: 8 }, { status: 201 }),
    });

    await user.click(
      (await screen.findAllByRole('button', { name: 'Agregar cuenta' }))[0] as HTMLElement,
    );
    await user.click(screen.getByRole('button', { name: 'Crear cuenta' }));
    expect(await screen.findByText('Elija el banco de la lista.')).toBeDefined();
    expect(screen.getAllByText('Este dato es obligatorio.')).toHaveLength(2);

    await user.selectOptions(screen.getByLabelText('Banco'), 'Banco Industrial');
    await user.selectOptions(screen.getByLabelText('Tipo de cuenta'), 'Savings');
    await user.type(screen.getByLabelText('Número de cuenta'), '555');
    await user.type(screen.getByLabelText('Titular'), 'Pastelería');
    await user.click(screen.getByRole('button', { name: 'Crear cuenta' }));

    await waitFor(() => {
      expect(calls.find((call) => call.method === 'POST')?.body).toEqual({
        bankName: 'Banco Industrial',
        accountType: 'Savings',
        accountNumber: '555',
        holderName: 'Pastelería',
        instructions: null,
        isActive: true,
      });
    });
  });

  it('says an account is repeated and sends the corrected one as a new operation', async () => {
    const { user, calls } = await open([account()], {
      'POST /api/v1/admin/bank-accounts': apiError(409, 'CONFLICT'),
    });

    await user.click(await screen.findByRole('button', { name: 'Agregar cuenta' }));
    await user.selectOptions(screen.getByLabelText('Banco'), 'Banco Industrial');
    await user.type(screen.getByLabelText('Número de cuenta'), '001-234');
    await user.type(screen.getByLabelText('Titular'), 'Pastelería');
    const create = screen.getByRole('button', { name: 'Crear cuenta' });
    await user.click(create);
    expect(await screen.findByText(/Ya hay una cuenta registrada/)).toBeDefined();
    await user.click(create);

    await waitFor(() => {
      expect(calls.filter((call) => call.method === 'POST')).toHaveLength(2);
    });
    const [first, second] = calls.filter((call) => call.method === 'POST');
    expect(second?.headers.get('Idempotency-Key')).not.toBe(first?.headers.get('Idempotency-Key'));
  });

  it('makes the bank be chosen again for a saved name that is not on the list', async () => {
    const { user, calls } = await open([account()]);

    await user.click(await screen.findByRole('button', { name: 'Editar' }));
    await user.click(screen.getByRole('button', { name: 'Guardar cambios' }));

    expect(await screen.findByText('Elija el banco de la lista.')).toBeDefined();
    expect(calls.some((call) => call.method === 'PUT')).toBe(false);
  });

  it('removes an account by deactivating it, and shows why the server refuses', async () => {
    const { user, calls } = await open([account()], {
      'PUT /api/v1/admin/bank-accounts/7': apiError(409, 'CONFLICT'),
    });

    await user.click(await screen.findByRole('button', { name: 'Quitar' }));
    await user.click(screen.getByRole('button', { name: 'Sí, quitarla' }));

    expect(await screen.findByRole('alert')).toBeDefined();
    expect(calls.find((call) => call.method === 'PUT')?.body).toMatchObject({
      accountNumber: '001-234',
      isActive: false,
    });
  });
});
