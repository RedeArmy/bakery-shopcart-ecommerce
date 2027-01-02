// cspell:disable
import { cleanup, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { auth } from '../../src/shared/auth';
import '../../src/shared/i18n';
import { apiError, installFakeApi, json, session } from './support/fake-api';
import { renderApp, resetSession, signInAs, signInAsGuest } from './support/render';

beforeEach(async () => {
  await resetSession();
});

afterEach(async () => {
  cleanup();
  await resetSession();
  vi.unstubAllGlobals();
});

const token = 'a'.repeat(64);

/** Una sesión cuyo correo todavía no se confirmó. */
async function signInUnverified(): Promise<void> {
  const signedIn = session();
  installFakeApi({
    'POST /api/v1/auth/login': json({
      ...signedIn,
      user: { ...signedIn.user, emailVerified: false },
    }),
  });
  await auth.login('ana@shopcart.test', 'a long password');
}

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
    expect(api.calls).toHaveLength(1);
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
    expect(api.calls).toHaveLength(0);
  });

  it('confirms the address only when the button is pressed', async () => {
    const api = installFakeApi({
      'POST /api/v1/auth/email/verify': new Response(null, { status: 204 }),
    });
    const user = userEvent.setup();
    renderApp(`/verify-email#token=${token}`);

    const button = await screen.findByRole('button', { name: 'Confirmar mi correo' });
    expect(api.calls).toHaveLength(0);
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

  it('changes the password and says the other sessions are closed', async () => {
    await signInAs('Customer');
    const api = installFakeApi({
      'POST /api/v1/auth/password/change': json(session('Ana', 'Customer', 'token-2')),
    });
    const user = userEvent.setup();
    renderApp('/account');

    await user.type(await screen.findByLabelText('Contraseña actual'), 'la-clave-de-antes');
    await user.type(screen.getByLabelText('Contraseña nueva'), 'otra-clave-larga');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    expect(await screen.findByText(/Contraseña cambiada/)).toBeDefined();
    expect(api.calls.find((call) => call.path === '/api/v1/auth/password/change')?.body).toEqual({
      currentPassword: 'la-clave-de-antes',
      newPassword: 'otra-clave-larga',
    });
  });

  it('sends the verification link again to an unconfirmed address', async () => {
    await signInUnverified();
    const api = installFakeApi({
      'POST /api/v1/auth/email/verification': new Response(null, { status: 202 }),
    });
    const user = userEvent.setup();
    renderApp('/account');

    await user.click(await screen.findByRole('button', { name: 'Enviarme el enlace otra vez' }));

    expect(await screen.findByRole('status')).toBeDefined();
    expect(api.calls.map((call) => call.path)).toContain('/api/v1/auth/email/verification');
  });

  it('says why the link could not be sent again', async () => {
    await signInUnverified();
    installFakeApi({ 'POST /api/v1/auth/email/verification': apiError(429, 'TOO_MANY_REQUESTS') });
    const user = userEvent.setup();
    renderApp('/account');

    await user.click(await screen.findByRole('button', { name: 'Enviarme el enlace otra vez' }));

    expect(await screen.findByRole('alert')).toBeDefined();
  });

  it('stops saying the address is unconfirmed once it is confirmed', async () => {
    await signInUnverified();
    installFakeApi({ 'POST /api/v1/auth/email/verify': new Response(null, { status: 204 }) });

    await auth.verifyEmail(token);
    renderApp('/account');

    expect(await screen.findByLabelText('Contraseña actual')).toBeDefined();
    expect(screen.queryByRole('button', { name: 'Enviarme el enlace otra vez' })).toBeNull();
  });

  it('sends a guest to create an account first', async () => {
    await signInAsGuest();
    installFakeApi({});
    renderApp('/account');

    expect(await screen.findByRole('heading', { name: 'Crear cuenta' })).toBeDefined();
  });

  it('downloads the own data as a file', async () => {
    installFakeApi({ 'POST /api/v1/auth/login': json(session()) });
    await auth.login('ana@shopcart.test', 'a long password');
    const saved = vi.fn(() => 'blob:datos');
    vi.stubGlobal('URL', Object.assign(URL, { createObjectURL: saved, revokeObjectURL: vi.fn() }));
    const api = installFakeApi({
      'GET /api/v1/account/data': json({ profile: {}, addresses: [], orders: [] }),
    });
    const user = userEvent.setup();
    renderApp('/account');

    await user.click(await screen.findByRole('button', { name: 'Descargar mis datos' }));

    await vi.waitFor(() => {
      expect(saved).toHaveBeenCalledOnce();
    });
    expect(api.calls.some((call) => call.path === '/api/v1/account/data')).toBe(true);
  });

  it('erases the account only after the warning and the password', async () => {
    installFakeApi({ 'POST /api/v1/auth/login': json(session()) });
    await auth.login('ana@shopcart.test', 'a long password');
    const api = installFakeApi({
      'POST /api/v1/account/erasure': new Response(null, { status: 204 }),
    });
    const user = userEvent.setup();
    renderApp('/account');

    await user.click(await screen.findByRole('button', { name: 'Eliminar mi cuenta' }));
    const confirm = screen.getByRole('button', { name: 'Eliminar definitivamente' });
    expect(confirm.hasAttribute('disabled')).toBe(true);
    await user.type(
      screen.getAllByLabelText('Contraseña actual').at(-1) as HTMLElement,
      'a long password',
    );
    await user.click(confirm);

    await vi.waitFor(() => {
      expect(auth.getState().status).toBe('anonymous');
    });
    expect(await screen.findByText('Su cuenta se eliminó y cerramos la sesión.')).toBeTruthy();
    expect(api.calls.find((call) => call.path === '/api/v1/account/erasure')?.body).toEqual({
      password: 'a long password',
    });
  });

  it('keeps the account while an order is open', async () => {
    installFakeApi({ 'POST /api/v1/auth/login': json(session()) });
    await auth.login('ana@shopcart.test', 'a long password');
    installFakeApi({
      'POST /api/v1/account/erasure': apiError(422, 'ACCOUNT_HAS_OPEN_ORDERS'),
    });
    const user = userEvent.setup();
    renderApp('/account');

    await user.click(await screen.findByRole('button', { name: 'Eliminar mi cuenta' }));
    await user.type(
      screen.getAllByLabelText('Contraseña actual').at(-1) as HTMLElement,
      'a long password',
    );
    await user.click(screen.getByRole('button', { name: 'Eliminar definitivamente' }));

    expect((await screen.findByRole('alert')).textContent).toContain('en curso');
    expect(auth.getState().status).toBe('authenticated');
  });
});
