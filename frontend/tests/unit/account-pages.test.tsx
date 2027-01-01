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

const token = 'a'.repeat(64);

describe('the account pages', () => {
  it('asks for the link without saying whether the address has an account', async () => {
    const api = installFakeApi({
      'POST /api/v1/auth/password/forgot': new Response(null, { status: 202 }),
    });
    const user = userEvent.setup();
    renderApp('/forgot-password');

    await user.type(await screen.findByLabelText('Correo electrónico'), 'ana@cuentas.test');
    await user.click(screen.getByRole('button', { name: 'Enviar el enlace' }));

    expect((await screen.findByRole('status')).textContent).toContain(
      'Si ese correo tiene una cuenta',
    );
    expect(api.calls.length).toBe(1);
  });

  it('sets the new password with the token of the link', async () => {
    const api = installFakeApi({
      'POST /api/v1/auth/password/reset': new Response(null, { status: 204 }),
    });
    const user = userEvent.setup();
    renderApp(`/reset-password#token=${token}`);

    await user.type(await screen.findByLabelText('Contraseña nueva'), 'otra-clave-larga');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    expect((await screen.findByRole('status')).textContent).toContain('Su contraseña cambió');
    expect(api.calls[0]?.body).toEqual({ token, password: 'otra-clave-larga' });
  });

  it('says a link without a token does not work', async () => {
    installFakeApi({});
    renderApp('/verify-email');

    expect((await screen.findByRole('alert')).textContent).toContain('El enlace no sirve');
  });

  it('says a truncated link does not work, without sending it', async () => {
    const api = installFakeApi({});
    renderApp(`/reset-password#token=${token.slice(0, 30)}`);

    expect((await screen.findByRole('alert')).textContent).toContain('El enlace no sirve');
    expect(api.calls.length).toBe(0);
  });

  it('confirms the address only when the button is pressed', async () => {
    const api = installFakeApi({
      'POST /api/v1/auth/email/verify': new Response(null, { status: 204 }),
    });
    const user = userEvent.setup();
    renderApp(`/verify-email#token=${token}`);

    const button = await screen.findByRole('button', { name: 'Confirmar mi correo' });
    expect(api.calls.length).toBe(0);
    await user.click(button);

    expect((await screen.findByRole('status')).textContent).toContain('Correo confirmado');
  });

  it('shows why the current password was refused', async () => {
    await signInAs('Customer');
    installFakeApi({
      'POST /api/v1/auth/password/change': json(
        { error: { code: 'WRONG_PASSWORD', message: 'x' } },
        { status: 422 },
      ),
    });
    const user = userEvent.setup();
    renderApp('/account');

    await user.type(await screen.findByLabelText('Contraseña actual'), 'mala');
    await user.type(screen.getByLabelText('Contraseña nueva'), 'otra-clave-larga');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    expect((await screen.findByRole('alert')).textContent).toContain(
      'La contraseña actual no es correcta',
    );
  });
});
