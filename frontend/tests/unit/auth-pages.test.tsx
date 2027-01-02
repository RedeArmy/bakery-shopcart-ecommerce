// cspell:disable
import { cleanup, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import '../../src/shared/i18n';
import { apiError, installFakeApi, json, session } from './support/fake-api';
import { category, page, product, renderApp, resetSession, signInAs } from './support/render';

afterEach(async () => {
  cleanup();
  await resetSession();
  vi.unstubAllGlobals();
});

const catalogueRoutes = {
  'GET /api/v1/categories': json([category(1, 'Pasteles')]),
  'GET /api/v1/products': json(page([product(1, 'Pastel Tres Leches', '145.00', '260.00')])),
};

describe('sign in page', () => {
  it('shows the Spanish field errors and does not call the server when the form is empty', async () => {
    const { calls } = installFakeApi({});
    renderApp('/login');
    await userEvent.click(await screen.findByRole('button', { name: 'Iniciar sesión' }));
    expect(await screen.findByText('Escriba su correo electrónico.')).toBeDefined();
    expect(screen.getByText('Escriba su contraseña.')).toBeDefined();
    expect(calls).toEqual([]);
  });

  it('marks the invalid field for assistive technology', async () => {
    renderApp('/login');
    await userEvent.type(await screen.findByLabelText('Correo electrónico'), 'no-es-correo');
    await userEvent.click(screen.getByRole('button', { name: 'Iniciar sesión' }));
    const field = screen.getByLabelText('Correo electrónico');
    await waitFor(() => {
      expect(field.getAttribute('aria-invalid')).toBe('true');
    });
    expect(field.getAttribute('aria-describedby')).toBeTruthy();
    expect(screen.getByText('El correo no parece válido.')).toBeDefined();
  });

  it('signs in and returns the customer to where they were heading', async () => {
    const { calls } = installFakeApi({
      'POST /api/v1/auth/login': json(session('Ana López')),
      ...catalogueRoutes,
    });
    const { router } = renderApp({ pathname: '/login', state: { from: '/catalogue?q=pastel' } });
    await userEvent.type(await screen.findByLabelText('Correo electrónico'), 'ana@shopcart.test');
    await userEvent.type(screen.getByLabelText('Contraseña'), 'a long password');
    await userEvent.click(screen.getByRole('button', { name: 'Iniciar sesión' }));

    await waitFor(() => {
      expect(router.state.location.pathname).toBe('/catalogue');
    });
    expect(router.state.location.search).toBe('?q=pastel');
    expect(calls.find((call) => call.path === '/api/v1/auth/login')?.body).toEqual({
      email: 'ana@shopcart.test',
      password: 'a long password',
    });
    expect(await screen.findByText('Ana López')).toBeDefined();
  });

  it('says the credentials are wrong without revealing which one', async () => {
    installFakeApi({ 'POST /api/v1/auth/login': apiError(401, 'INVALID_CREDENTIALS') });
    renderApp('/login');
    await userEvent.type(await screen.findByLabelText('Correo electrónico'), 'ana@shopcart.test');
    await userEvent.type(screen.getByLabelText('Contraseña'), 'wrong password');
    await userEvent.click(screen.getByRole('button', { name: 'Iniciar sesión' }));
    expect((await screen.findByRole('alert')).textContent).toBe(
      'El correo o la contraseña no son correctos.',
    );
  });

  it('tells a locked account until what time it is blocked', async () => {
    installFakeApi({
      'POST /api/v1/auth/login': apiError(423, 'ACCOUNT_LOCKED', {
        lockedUntil: '2030-01-01T15:30:00Z',
      }),
    });
    renderApp('/login');
    await userEvent.type(await screen.findByLabelText('Correo electrónico'), 'ana@shopcart.test');
    await userEvent.type(screen.getByLabelText('Contraseña'), 'x');
    await userEvent.click(screen.getByRole('button', { name: 'Iniciar sesión' }));
    expect((await screen.findByRole('alert')).textContent).toMatch(
      /^La cuenta está bloqueada hasta las \d{1,2}:\d{2}/,
    );
  });

  it('says there is no connection when the server cannot be reached', async () => {
    installFakeApi({ 'POST /api/v1/auth/login': () => Promise.reject(new TypeError('Failed')) });
    renderApp('/login');
    await userEvent.type(await screen.findByLabelText('Correo electrónico'), 'ana@shopcart.test');
    await userEvent.type(screen.getByLabelText('Contraseña'), 'x');
    await userEvent.click(screen.getByRole('button', { name: 'Iniciar sesión' }));
    expect((await screen.findByRole('alert')).textContent).toContain('No hay conexión');
  });

  it('disables the button while the request is in flight so a double click sends it once', async () => {
    let release: (response: Response) => void = () => undefined;
    const { calls } = installFakeApi({
      'POST /api/v1/auth/login': () => new Promise<Response>((resolve) => (release = resolve)),
      ...catalogueRoutes,
    });
    renderApp('/login');
    await userEvent.type(await screen.findByLabelText('Correo electrónico'), 'ana@shopcart.test');
    await userEvent.type(screen.getByLabelText('Contraseña'), 'x');
    const button = screen.getByRole('button', { name: 'Iniciar sesión' });
    await userEvent.dblClick(button);

    await waitFor(() => {
      expect(screen.getByRole('button', { name: 'Un momento…' })).toBeDefined();
    });
    expect(screen.getByRole('button', { name: 'Un momento…' }).hasAttribute('disabled')).toBe(true);
    expect(calls.filter((call) => call.path === '/api/v1/auth/login')).toHaveLength(1);
    release(json(session()));
  });

  it('sends a customer who is already signed in away from the form', async () => {
    await signInAs('Customer');
    installFakeApi(catalogueRoutes);
    const { router } = renderApp('/login');
    await waitFor(() => {
      expect(router.state.location.pathname).toBe('/');
    });
  });
});

const challenge = (step: 'verify' | 'enrol') =>
  json({ step, challengeToken: 'c'.repeat(40), expiresIn: 300 }, { status: 202 });

const signInStaff = async (): Promise<void> => {
  await userEvent.type(await screen.findByLabelText('Correo electrónico'), 'marta@shopcart.test');
  await userEvent.type(screen.getByLabelText('Contraseña'), 'a long password');
  await userEvent.click(screen.getByRole('button', { name: 'Iniciar sesión' }));
};

describe('second factor of the staff', () => {
  it('asks for the code after the password, then opens the session', async () => {
    const { calls } = installFakeApi({
      'POST /api/v1/auth/login': challenge('verify'),
      'POST /api/v1/auth/second-factor/verify': json(session('Marta')),
      ...catalogueRoutes,
    });
    const { router } = renderApp('/login');
    await signInStaff();

    expect(await screen.findByText('Verificación en dos pasos')).toBeDefined();
    // Con la contraseña sola todavía no hay sesión
    expect(router.state.location.pathname).toBe('/login');
    await userEvent.type(screen.getByLabelText('Código'), '123456');
    await userEvent.click(screen.getByRole('button', { name: 'Verificar' }));

    await waitFor(() => {
      expect(router.state.location.pathname).not.toBe('/login');
    });
    expect(calls.find((call) => call.path === '/api/v1/auth/second-factor/verify')?.body).toEqual({
      challengeToken: 'c'.repeat(40),
      code: '123456',
    });
  });

  it('does not let a wrong code in and keeps the step so the person can try again', async () => {
    installFakeApi({
      'POST /api/v1/auth/login': challenge('verify'),
      'POST /api/v1/auth/second-factor/verify': apiError(401, 'SECOND_FACTOR_INVALID'),
    });
    const { router } = renderApp('/login');
    await signInStaff();
    await userEvent.type(await screen.findByLabelText('Código'), '000000');
    await userEvent.click(screen.getByRole('button', { name: 'Verificar' }));

    expect((await screen.findByRole('alert')).textContent).toBe(
      'El código no es correcto o ya se usó.',
    );
    expect(router.state.location.pathname).toBe('/login');
    expect(screen.getByLabelText('Código')).toBeDefined();
  });

  it('asks for a code of at least six characters before calling the server', async () => {
    const { calls } = installFakeApi({ 'POST /api/v1/auth/login': challenge('verify') });
    renderApp('/login');
    await signInStaff();
    await userEvent.type(await screen.findByLabelText('Código'), '123');
    await userEvent.click(screen.getByRole('button', { name: 'Verificar' }));

    expect(await screen.findByText('El código tiene al menos 6 caracteres.')).toBeDefined();
    expect(calls.filter((call) => call.path.includes('second-factor'))).toEqual([]);
  });

  it('goes back to the password when the step expired', async () => {
    installFakeApi({
      'POST /api/v1/auth/login': challenge('verify'),
      'POST /api/v1/auth/second-factor/verify': apiError(401, 'CHALLENGE_INVALID'),
    });
    renderApp('/login');
    await signInStaff();
    await userEvent.type(await screen.findByLabelText('Código'), '123456');
    await userEvent.click(screen.getByRole('button', { name: 'Verificar' }));

    expect((await screen.findByRole('alert')).textContent).toBe(
      'El paso venció. Inicie sesión de nuevo.',
    );
    expect(screen.getByLabelText('Contraseña')).toBeDefined();
  });

  it('lets the person go back from the code to the password', async () => {
    installFakeApi({ 'POST /api/v1/auth/login': challenge('verify') });
    renderApp('/login');
    await signInStaff();
    await userEvent.click(await screen.findByRole('button', { name: 'Volver' }));

    expect(await screen.findByLabelText('Contraseña')).toBeDefined();
  });

  it('sets the factor up, shows the recovery codes first and only then opens the session', async () => {
    const codes = ['ABCDE-23456', 'FGHJK-78923'];
    const { calls } = installFakeApi({
      'POST /api/v1/auth/login': challenge('enrol'),
      'POST /api/v1/auth/second-factor/enrolment': json({
        secret: 'ABCDEFGHIJKLMNOP',
        provisioningUri:
          'otpauth://totp/Luca%27s%20Bakery:marta%40shopcart.test?secret=ABCDEFGHIJKLMNOP',
      }),
      'POST /api/v1/auth/second-factor/enrolment/confirm': json({
        recoveryCodes: codes,
        session: session('Marta'),
      }),
      ...catalogueRoutes,
    });
    const { router } = renderApp('/login');
    await signInStaff();

    expect(await screen.findByText('Proteja su cuenta')).toBeDefined();
    expect((await screen.findByTestId('second-factor-secret')).textContent).toBe(
      'ABCD EFGH IJKL MNOP',
    );
    expect(
      screen.getByRole('link', { name: 'Abrir en mi aplicación' }).getAttribute('href'),
    ).toContain('otpauth://totp/');
    await userEvent.type(screen.getByLabelText('Código'), '654321');
    await userEvent.click(screen.getByRole('button', { name: 'Activar y entrar' }));

    expect(await screen.findByText('Guarde sus códigos de recuperación')).toBeDefined();
    for (const code of codes) expect(screen.getByText(code)).toBeDefined();
    // Los códigos se ven antes de abrir la sesión: todavía se está en la pantalla de inicio de sesión
    expect(router.state.location.pathname).toBe('/login');
    expect(calls.find((call) => call.path.endsWith('/enrolment/confirm'))?.body).toEqual({
      challengeToken: 'c'.repeat(40),
      code: '654321',
    });

    await userEvent.click(screen.getByRole('button', { name: 'Ya los guardé, continuar' }));
    await waitFor(() => {
      expect(router.state.location.pathname).not.toBe('/login');
    });
  });

  it('asks for the secret only once', async () => {
    const { calls } = installFakeApi({
      'POST /api/v1/auth/login': challenge('enrol'),
      'POST /api/v1/auth/second-factor/enrolment': json({
        secret: 'ABCDEFGHIJKLMNOP',
        provisioningUri: 'otpauth://totp/x?secret=ABCDEFGHIJKLMNOP',
      }),
    });
    renderApp('/login');
    await signInStaff();
    await screen.findByTestId('second-factor-secret');

    expect(calls.filter((call) => call.path.endsWith('/second-factor/enrolment'))).toHaveLength(1);
  });

  it('shows the reason when the setup is refused', async () => {
    installFakeApi({
      'POST /api/v1/auth/login': challenge('enrol'),
      'POST /api/v1/auth/second-factor/enrolment': apiError(409, 'SECOND_FACTOR_ALREADY_ENROLLED'),
    });
    renderApp('/login');
    await signInStaff();

    expect((await screen.findByRole('alert')).textContent).toBe(
      'Esta cuenta ya tiene el segundo factor activado.',
    );
  });
});

describe('register page', () => {
  it('validates every field in Spanish before sending anything', async () => {
    const { calls } = installFakeApi({});
    renderApp('/register');
    await userEvent.click(await screen.findByRole('checkbox', { name: /Acepto/ }));
    await userEvent.click(await screen.findByRole('button', { name: 'Crear cuenta' }));
    expect(await screen.findByText('Escriba su nombre.')).toBeDefined();
    expect(screen.getByText('Escriba su correo electrónico.')).toBeDefined();
    expect(screen.getByText('La contraseña debe tener al menos 10 caracteres.')).toBeDefined();
    expect(calls).toEqual([]);
  });

  it('shows the password hint and marks the phone as optional', async () => {
    renderApp('/register');
    expect(await screen.findByText('Mínimo 10 caracteres.')).toBeDefined();
    expect(screen.getByText('(opcional)')).toBeDefined();
  });

  it('creates the account, signs in and goes home', async () => {
    const { calls } = installFakeApi({
      'POST /api/v1/auth/register': json({ idUser: 9 }, { status: 201 }),
      'POST /api/v1/auth/login': json(session('Bea Díaz')),
      ...catalogueRoutes,
    });
    const { router } = renderApp('/register');
    await userEvent.type(await screen.findByLabelText('Nombre completo'), 'Bea Díaz');
    await userEvent.type(screen.getByLabelText('Correo electrónico'), 'bea@shopcart.test');
    await userEvent.type(screen.getByLabelText(/Contraseña/), 'a long password');
    await userEvent.click(await screen.findByRole('checkbox', { name: /Acepto/ }));
    await userEvent.click(screen.getByRole('button', { name: 'Crear cuenta' }));

    await waitFor(() => {
      expect(router.state.location.pathname).toBe('/');
    });
    expect(calls.find((call) => call.path === '/api/v1/auth/register')?.body).toEqual({
      termsVersion: '2027-01-01',
      email: 'bea@shopcart.test',
      password: 'a long password',
      fullName: 'Bea Díaz',
      phone: null,
    });
  });

  it('puts a repeated e-mail on its own field, not in a generic message', async () => {
    installFakeApi({ 'POST /api/v1/auth/register': apiError(409, 'EMAIL_ALREADY_REGISTERED') });
    renderApp('/register');
    await userEvent.type(await screen.findByLabelText('Nombre completo'), 'Bea');
    await userEvent.type(screen.getByLabelText('Correo electrónico'), 'bea@shopcart.test');
    await userEvent.type(screen.getByLabelText(/Contraseña/), 'a long password');
    await userEvent.click(await screen.findByRole('checkbox', { name: /Acepto/ }));
    await userEvent.click(screen.getByRole('button', { name: 'Crear cuenta' }));

    const message = await screen.findByText('Ya existe una cuenta con ese correo.');
    expect(message.id).toBe(`${screen.getByLabelText('Correo electrónico').id}-error`);
  });

  it('puts a breached password on its own field', async () => {
    installFakeApi({ 'POST /api/v1/auth/register': apiError(400, 'PASSWORD_BREACHED') });
    renderApp('/register');
    await userEvent.type(await screen.findByLabelText('Nombre completo'), 'Bea');
    await userEvent.type(screen.getByLabelText('Correo electrónico'), 'bea@shopcart.test');
    await userEvent.type(screen.getByLabelText(/Contraseña/), 'a long password');
    await userEvent.click(await screen.findByRole('checkbox', { name: /Acepto/ }));
    await userEvent.click(screen.getByRole('button', { name: 'Crear cuenta' }));

    const message = await screen.findByText(/apareció en una filtración/);
    expect(message.id).toBe(`${screen.getByLabelText(/Contraseña/).id}-error`);
  });
});
