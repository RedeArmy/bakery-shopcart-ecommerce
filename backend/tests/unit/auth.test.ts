import express from 'express';
import request from 'supertest';
import { beforeEach, describe, expect, it } from 'vitest';
import { AuthService } from '../../src/modules/auth/application/auth-service.js';
import type {
  AuthRepositoryPort,
  UserRecord,
} from '../../src/modules/auth/application/auth-service.js';
import { createAuthRouter } from '../../src/modules/auth/presentation/auth.routes.js';
import { createAuthenticate } from '../../src/platform/http/authentication.js';
import { createErrorHandler } from '../../src/platform/http/error-handler.js';
import { createLogger } from '../../src/platform/logging/logger.js';
import { createTokenService } from '../../src/platform/security/tokens.js';
import { AppError } from '../../src/shared-kernel/index.js';

const logger = createLogger({ LOG_LEVEL: 'silent', NODE_ENV: 'test' });
const clock = { now: () => new Date('2030-06-01T12:00:00Z') };
const tokens = createTokenService(
  {
    accessSecret: 'a-test-secret-of-sufficient-length',
    refreshPepper: 'a-test-pepper-of-sufficient-length',
    accessMinutes: 15,
    refreshDays: 7,
  },
  clock,
);

const errorCodeOf = (response: { body: unknown }): string =>
  (response.body as { error: { code: string } }).error.code;

interface FakeUser extends UserRecord {
  passwordHash: string;
}

class FakeRepository implements AuthRepositoryPort {
  readonly users: FakeUser[] = [];
  readonly saved: { idUser: number; tokenHash: string }[] = [];

  /** Siembra la cuenta con la que se prueba: el alta la hace el backend .NET */
  addAccount(input: {
    email: string;
    passwordHash: string;
    fullName: string;
    phone: string | null;
  }) {
    const idUser = this.users.length + 1;
    this.users.push({
      idUser,
      role: 'Customer',
      email: input.email,
      fullName: input.fullName,
      phone: input.phone,
      isActive: true,
      isGuest: false,
      passwordHash: input.passwordHash,
    });
  }
  findById(idUser: number): Promise<UserRecord | null> {
    return Promise.resolve(this.users.find((user) => user.idUser === idUser) ?? null);
  }
  saveRefreshToken(input: { idUser: number; tokenHash: string }) {
    this.saved.push({ idUser: input.idUser, tokenHash: input.tokenHash });
    return Promise.resolve();
  }
  createGuest() {
    const idUser = this.users.length + 1;
    this.users.push({
      idUser,
      role: 'Customer',
      email: `guest-${idUser}@guest.invalid`,
      fullName: 'Guest',
      phone: null,
      isActive: true,
      isGuest: true,
      passwordHash: '!',
    });
    return Promise.resolve(idUser);
  }
  setGuestContact(input: {
    idUser: number;
    email: string;
    fullName: string;
    phone: string | null;
  }) {
    if (this.users.some((user) => !user.isGuest && user.email === input.email)) {
      return Promise.reject(
        new AppError(409, 'EMAIL_BELONGS_TO_ACCOUNT', 'The email belongs to a registered account'),
      );
    }
    const user = this.users.find((candidate) => candidate.idUser === input.idUser);
    if (user === undefined)
      return Promise.reject(new AppError(404, 'NOT_FOUND', 'Account not found'));
    user.email = input.email;
    user.fullName = input.fullName;
    user.phone = input.phone;
    return Promise.resolve();
  }
}

const passThrough: express.RequestHandler = (_req, _res, next) => {
  next();
};

function build(repository: FakeRepository, secure = false) {
  const service = new AuthService(repository, tokens, clock, 15);
  const app = express();
  app.use((_req, res, next) => {
    res.locals['requestId'] = 'test-request';
    next();
  });
  app.use(express.json());
  app.use(
    createAuthRouter({
      service,
      authenticate: createAuthenticate(tokens),
      limitAuthentication: passThrough,
      refreshCookie: { maxAgeMs: 7 * 24 * 3600 * 1000, secure },
    }),
  );
  app.use(createErrorHandler(logger));
  return app;
}

const account = {
  email: 'ana@shopcart.test',
  password: 'a long enough password',
  fullName: 'Ana',
  phone: null,
};

const addAccount = (repository: FakeRepository): void => {
  const { password, ...data } = account;
  repository.addAccount({ ...data, passwordHash: `hashed:${password}` });
};

describe('guest refresh token cookie (ADR-0026)', () => {
  const cookieOf = (response: { headers: Record<string, unknown> }): string[] =>
    (response.headers['set-cookie'] as string[] | undefined) ?? [];

  it('sets the cookie with the attributes that keep scripts and other sites out', async () => {
    const response = await request(build(new FakeRepository())).post('/auth/guest');
    expect(response.status).toBe(201);
    const [cookie] = cookieOf(response);
    const body = response.body as { refreshToken: string };
    expect(cookie).toContain(`refreshToken=${body.refreshToken}`);
    expect(cookie).toContain('Path=/api/v1/auth');
    expect(cookie).toContain('Max-Age=604800');
    expect(cookie).toContain('HttpOnly');
    expect(cookie).toContain('SameSite=Strict');
    expect(cookie).not.toContain('Secure');
  });

  it('adds Secure when the application is served over https', async () => {
    const response = await request(build(new FakeRepository(), true)).post('/auth/guest');
    expect(cookieOf(response)[0]).toContain('Secure');
  });
});

describe('guest accounts', () => {
  let repository: FakeRepository;
  beforeEach(() => {
    repository = new FakeRepository();
  });

  const startGuest = async (app: express.Express) => {
    const response = await request(app).post('/auth/guest');
    return {
      response,
      token: (response.body as { accessToken: string }).accessToken,
    };
  };

  it('opens a guest session with its own refresh cookie and no email of its own', async () => {
    const response = await request(build(repository)).post('/auth/guest');
    expect(response.status).toBe(201);
    const body = response.body as {
      accessToken: string;
      refreshToken: string;
      user: { isGuest: boolean; role: string; email: string };
    };
    expect(body.user.isGuest).toBe(true);
    expect(body.user.role).toBe('Customer');
    expect(body.user.email).toMatch(/@guest\.invalid$/);
    expect(body.accessToken.split('.')).toHaveLength(3);
    // El refresh token viaja en la cookie HttpOnly y su hash queda guardado, no el token
    const cookie = response.headers['set-cookie']?.[0] ?? '';
    expect(cookie).toContain(`refreshToken=${body.refreshToken}`);
    expect(cookie).toContain('HttpOnly');
    expect(repository.saved).toHaveLength(1);
    expect(repository.saved[0]?.tokenHash).not.toBe(body.refreshToken);
  });

  it('saves the contact data of the guest with a normalised email and a null phone when none is given', async () => {
    const app = build(repository);
    const { token } = await startGuest(app);
    const response = await request(app)
      .put('/auth/guest/contact')
      .set('Authorization', `Bearer ${token}`)
      .send({ email: ' Maria@Example.TEST ', fullName: ' Maria ' });
    expect(response.status).toBe(200);
    expect(repository.users[0]).toMatchObject({
      email: 'maria@example.test',
      fullName: 'Maria',
      phone: null,
    });
  });

  it('refuses the email of a registered account with its own code', async () => {
    addAccount(repository);
    const app = build(repository);
    const { token } = await startGuest(app);
    const response = await request(app)
      .put('/auth/guest/contact')
      .set('Authorization', `Bearer ${token}`)
      .send({ email: 'ana@shopcart.test', fullName: 'Impostor' });
    expect(response.status).toBe(409);
    expect(errorCodeOf(response)).toBe('EMAIL_BELONGS_TO_ACCOUNT');
  });

  it('refuses a contact without a valid email, and asks to be signed in', async () => {
    const app = build(repository);
    const { token } = await startGuest(app);
    const invalid = await request(app)
      .put('/auth/guest/contact')
      .set('Authorization', `Bearer ${token}`)
      .send({ email: 'not-an-email', fullName: 'Maria' });
    expect(invalid.status).toBe(400);
    const anonymous = await request(app)
      .put('/auth/guest/contact')
      .send({ email: 'maria@example.test', fullName: 'Maria' });
    expect(anonymous.status).toBe(401);
  });
});
