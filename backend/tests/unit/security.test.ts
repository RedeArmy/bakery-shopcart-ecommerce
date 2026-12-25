// cspell:ignore Ulwx
import express from 'express';
import request from 'supertest';
import { describe, expect, it } from 'vitest';
import { createAuthenticate, requireRole } from '../../src/platform/http/authentication.js';
import type { AccountState } from '../../src/platform/http/authentication.js';
import type { RoleName } from '../../src/platform/security/tokens.js';
import { createErrorHandler } from '../../src/platform/http/error-handler.js';
import { createIdempotency } from '../../src/platform/idempotency/idempotency.js';
import type {
  BeginResult,
  IdempotencyRequest,
  IdempotencyStorePort,
} from '../../src/platform/idempotency/idempotency.js';
import { createLogger } from '../../src/platform/logging/logger.js';
import {
  POLICIES,
  createMemoryRateLimitStore,
  createRateLimiter,
} from '../../src/platform/rate-limit/rate-limit.js';
import type { AccessClaims } from '../../src/platform/security/tokens.js';
import { accessKeyId, createTokenService } from '../../src/platform/security/tokens.js';
import { signAccessToken } from '../support/access-token.js';

const errorCode = (response: { body: unknown }): string =>
  (response.body as { error: { code: string } }).error.code;

const logger = createLogger({ LOG_LEVEL: 'silent', NODE_ENV: 'test' });
let nowMs = Date.parse('2030-06-01T12:00:00Z');
const clock = { now: () => new Date(nowMs) };
const SECRET = 'a-test-secret-of-sufficient-length';
const tokens = createTokenService({ accessSecret: SECRET }, clock);
const signAccess = (claims: AccessClaims, secret = SECRET): Promise<string> =>
  signAccessToken(secret, claims, { now: clock.now() });

describe('token service', () => {
  it('signs an access token that verifies and carries the user and the role', async () => {
    const token = await signAccess({ idUser: 7, role: 'Operator' });
    expect(await tokens.verifyAccess(token)).toEqual({ idUser: 7, role: 'Operator' });
  });

  it('rejects an expired token, a tampered token and garbage', async () => {
    const token = await signAccess({ idUser: 7, role: 'Customer' });
    const original = nowMs;
    nowMs += 16 * 60 * 1000;
    expect(await tokens.verifyAccess(token)).toBeNull();
    nowMs = original;
    expect(await tokens.verifyAccess(`${token.slice(0, -2)}xx`)).toBeNull();
    expect(await tokens.verifyAccess('not.a.token')).toBeNull();
  });

  it('rejects a token signed with another secret', async () => {
    const forged = await signAccess(
      { idUser: 1, role: 'Administrator' },
      'another-secret-of-sufficient-length',
    );
    expect(await tokens.verifyAccess(forged)).toBeNull();
  });

  it('rejects a token that is not signed with HS256, whatever it claims', async () => {
    const unsigned = `${Buffer.from('{"alg":"none"}').toString('base64url')}.${Buffer.from(
      '{"sub":"1","role":"Administrator","iss":"shopcart"}',
    ).toString('base64url')}.`;
    expect(await tokens.verifyAccess(unsigned)).toBeNull();
  });
});

describe('access key rotation', () => {
  const PREVIOUS = 'the-retired-secret-of-enough-length';
  const UNKNOWN = 'a-third-secret-that-nobody-configured';
  const claims: AccessClaims = { idUser: 7, role: 'Operator' };
  const rotating = createTokenService(
    { accessSecret: SECRET, previousAccessSecret: PREVIOUS },
    clock,
  );
  const sign = (secret: string, keyId?: string): Promise<string> =>
    signAccessToken(secret, claims, {
      now: clock.now(),
      ...(keyId === undefined ? {} : { keyId }),
    });

  it('derives the same key ids as the .NET backend', () => {
    // El mismo vector está en AccessKeyTests de .NET: si cambia uno, cambia el otro
    expect(
      accessKeyId(
        'tests-only-access-secret-0123456789abcdef-tests-only-access-secret-0123456789abcdef',
      ),
    ).toBe('NQUg8MPh');
    expect(accessKeyId('another-secret-that-is-long-enough-0000000')).toBe('23YdqCZp');
    expect(accessKeyId(SECRET)).toBe('wKacUlwx');
  });

  it('accepts the current and the previous key, with the kid of each or without one', async () => {
    expect(await rotating.verifyAccess(await sign(SECRET, accessKeyId(SECRET)))).toEqual(claims);
    expect(await rotating.verifyAccess(await sign(SECRET))).toEqual(claims);
    expect(await rotating.verifyAccess(await sign(PREVIOUS, accessKeyId(PREVIOUS)))).toEqual(
      claims,
    );
    expect(await rotating.verifyAccess(await sign(PREVIOUS))).toEqual(claims);
  });

  it('lets the kid decide: a signature of the other key does not pass under a kid that names this one', async () => {
    expect(await rotating.verifyAccess(await sign(PREVIOUS, accessKeyId(SECRET)))).toBeNull();
    expect(await rotating.verifyAccess(await sign(SECRET, accessKeyId(PREVIOUS)))).toBeNull();
    expect(await rotating.verifyAccess(await sign(SECRET, 'unknown1'))).toBeNull();
  });

  it('refuses a key that is not configured, and the previous one once it is removed', async () => {
    expect(await rotating.verifyAccess(await sign(UNKNOWN, accessKeyId(UNKNOWN)))).toBeNull();
    expect(await rotating.verifyAccess(await sign(UNKNOWN))).toBeNull();
    expect(await tokens.verifyAccess(await sign(PREVIOUS, accessKeyId(PREVIOUS)))).toBeNull();
    expect(await tokens.verifyAccess(await sign(PREVIOUS))).toBeNull();
  });

  it('does not accept an expired token because another key is still configured', async () => {
    const token = await sign(PREVIOUS, accessKeyId(PREVIOUS));
    const original = nowMs;
    nowMs += 16 * 60 * 1000;
    expect(await rotating.verifyAccess(token)).toBeNull();
    nowMs = original;
  });
});

function appWith(configure: (app: express.Express) => void): express.Express {
  const app = express();
  app.use((_req, res, next) => {
    res.locals['requestId'] = 'test-request';
    next();
  });
  app.use(express.json());
  configure(app);
  app.use(createErrorHandler(logger));
  return app;
}

/** Toda cuenta activa y sin revocaciones: lo que necesita quien no prueba la revocación. */
const active: AccountState = () => Promise.resolve({ isActive: true, tokenVersion: 0 });

describe('authentication middleware', () => {
  const protectedApp = appWith((app) => {
    app.get('/me', createAuthenticate(tokens, active), (_req, res) => {
      res.json({ ok: true });
    });
    app.get(
      '/admin',
      createAuthenticate(tokens, active),
      requireRole('Administrator'),
      (_req, res) => {
        res.json({ ok: true });
      },
    );
    app.get('/either', createAuthenticate(tokens, active, { optional: true }), (_req, res) => {
      res.json({ ok: true });
    });
  });

  it('answers 401 without a token and 401 with an invalid one', async () => {
    expect(errorCode(await request(protectedApp).get('/me'))).toBe('UNAUTHENTICATED');
    const bad = await request(protectedApp).get('/me').set('Authorization', 'Bearer nope');
    expect(bad.status).toBe(401);
    expect(errorCode(bad)).toBe('TOKEN_INVALID');
  });

  it('lets a valid token through and answers 403 when the role is not enough', async () => {
    const customer = await signAccess({ idUser: 1, role: 'Customer' });
    expect(
      (await request(protectedApp).get('/me').set('Authorization', `Bearer ${customer}`)).status,
    ).toBe(200);
    const forbidden = await request(protectedApp)
      .get('/admin')
      .set('Authorization', `Bearer ${customer}`);
    expect(forbidden.status).toBe(403);
    const admin = await signAccess({ idUser: 2, role: 'Administrator' });
    expect(
      (await request(protectedApp).get('/admin').set('Authorization', `Bearer ${admin}`)).status,
    ).toBe(200);
  });

  describe('revoked tokens', () => {
    const asked: number[] = [];
    const account = (state: Awaited<ReturnType<AccountState>>) =>
      appWith((app) => {
        const accounts: AccountState = (idUser) => {
          asked.push(idUser);
          return Promise.resolve(state);
        };
        app.all('/x', createAuthenticate(tokens, accounts), (_req, res) => {
          res.json({ ok: true });
        });
      });
    const call = async (
      state: Awaited<ReturnType<AccountState>>,
      role: RoleName,
      method: 'get' | 'post',
      version?: number,
    ) => {
      const token = await signAccess({
        idUser: 5,
        role,
        ...(version === undefined ? {} : { version }),
      });
      return request(account(state))[method]('/x').set('Authorization', `Bearer ${token}`);
    };

    it.each([
      ['the account does not exist', null],
      ['the account is inactive', { isActive: false, tokenVersion: 0 }],
      ['the version moved on', { isActive: true, tokenVersion: 1 }],
    ])('refuses staff requests and writes when %s', async (_name, state) => {
      const staff = await call(state, 'Operator', 'get');
      const write = await call(state, 'Customer', 'post');

      expect(staff.status).toBe(401);
      expect(errorCode(staff)).toBe('TOKEN_INVALID');
      expect(write.status).toBe(401);
    });

    it('accepts the current version', async () => {
      const current = { isActive: true, tokenVersion: 3 };

      expect((await call(current, 'Administrator', 'get', 3)).status).toBe(200);
    });

    it('does not ask for the account on the reads of a customer', async () => {
      asked.length = 0;

      expect((await call(null, 'Customer', 'get')).status).toBe(200);
      expect(asked).toEqual([]);
    });
  });

  it('lets a visitor through an optional route but never an invalid token', async () => {
    expect((await request(protectedApp).get('/either')).status).toBe(200);
    expect(
      (await request(protectedApp).get('/either').set('Authorization', 'Bearer nope')).status,
    ).toBe(401);
  });
});

class FakeStore implements IdempotencyStorePort {
  readonly calls: string[] = [];
  nextBegin: BeginResult = {
    outcome: 'New',
    httpStatus: null,
    responseBody: null,
    retryAfterSeconds: null,
  };
  completed: { httpStatus: number; body: string } | undefined;

  begin(): Promise<BeginResult> {
    this.calls.push('begin');
    return Promise.resolve(this.nextBegin);
  }
  complete(request: IdempotencyRequest & { httpStatus: number; body: string }): Promise<void> {
    this.calls.push('complete');
    this.completed = { httpStatus: request.httpStatus, body: request.body };
    return Promise.resolve();
  }
  fail(): Promise<void> {
    this.calls.push('fail');
    return Promise.resolve();
  }
}

describe('idempotency middleware', () => {
  const build = (store: FakeStore, handler: express.RequestHandler) => {
    const idempotent = createIdempotency(store, logger);
    return appWith((app) => {
      app.post(
        '/orders/:id/cancel',
        createAuthenticate(tokens, active),
        idempotent({ required: true }),
        handler,
      );
    });
  };
  const ok: express.RequestHandler = (_req, res) => {
    res.status(201).json({ done: true });
  };
  const auth = async () => `Bearer ${await signAccess({ idUser: 5, role: 'Customer' })}`;

  it('refuses a mutating request without the key', async () => {
    const response = await request(build(new FakeStore(), ok))
      .post('/orders/1/cancel')
      .set('Authorization', await auth())
      .send({});
    expect(response.status).toBe(400);
    expect(errorCode(response)).toBe('IDEMPOTENCY_KEY_REQUIRED');
  });

  it('refuses a key with an invalid format', async () => {
    const response = await request(build(new FakeStore(), ok))
      .post('/orders/1/cancel')
      .set('Authorization', await auth())
      .set('Idempotency-Key', 'short')
      .send({});
    expect(errorCode(response)).toBe('IDEMPOTENCY_KEY_INVALID');
  });

  it('runs the operation for a new key and stores the response before sending it', async () => {
    const store = new FakeStore();
    const response = await request(build(store, ok))
      .post('/orders/1/cancel')
      .set('Authorization', await auth())
      .set('Idempotency-Key', 'key-0001-abcd')
      .send({});
    expect(response.status).toBe(201);
    expect(store.calls).toEqual(['begin', 'complete']);
    expect(store.completed).toEqual({ httpStatus: 201, body: '{"done":true}' });
  });

  it('replays the stored response without running the operation', async () => {
    const store = new FakeStore();
    store.nextBegin = {
      outcome: 'Replay',
      httpStatus: 201,
      responseBody: '{"done":true}',
      retryAfterSeconds: null,
    };
    let ran = false;
    const response = await request(
      build(store, (_req, res) => {
        ran = true;
        res.json({});
      }),
    )
      .post('/orders/1/cancel')
      .set('Authorization', await auth())
      .set('Idempotency-Key', 'key-0001-abcd')
      .send({});
    expect(response.status).toBe(201);
    expect(response.headers['idempotent-replayed']).toBe('true');
    expect(response.body).toEqual({ done: true });
    expect(ran).toBe(false);
  });

  it('answers 409 with Retry-After while the first request is running', async () => {
    const store = new FakeStore();
    store.nextBegin = {
      outcome: 'InProgress',
      httpStatus: null,
      responseBody: null,
      retryAfterSeconds: 12,
    };
    const response = await request(build(store, ok))
      .post('/orders/1/cancel')
      .set('Authorization', await auth())
      .set('Idempotency-Key', 'key-0001-abcd')
      .send({});
    expect(response.status).toBe(409);
    expect(response.headers['retry-after']).toBe('12');
    expect(errorCode(response)).toBe('REQUEST_IN_PROGRESS');
  });

  it('answers 422 when the same key arrives with another body', async () => {
    const store = new FakeStore();
    store.nextBegin = {
      outcome: 'Mismatch',
      httpStatus: null,
      responseBody: null,
      retryAfterSeconds: null,
    };
    const response = await request(build(store, ok))
      .post('/orders/1/cancel')
      .set('Authorization', await auth())
      .set('Idempotency-Key', 'key-0001-abcd')
      .send({ other: 1 });
    expect(response.status).toBe(422);
    expect(errorCode(response)).toBe('IDEMPOTENCY_KEY_REUSED');
  });

  it('does not store a 5xx and frees the key so it can be retried', async () => {
    const store = new FakeStore();
    const response = await request(
      build(store, (_req, res) => {
        res.status(500).json({ error: 'boom' });
      }),
    )
      .post('/orders/1/cancel')
      .set('Authorization', await auth())
      .set('Idempotency-Key', 'key-0001-abcd')
      .send({});
    expect(response.status).toBe(500);
    expect(store.calls).toEqual(['begin', 'fail']);
  });

  it('stores a deterministic 4xx so the same answer is replayed', async () => {
    const store = new FakeStore();
    await request(
      build(store, (_req, res) => {
        res.status(422).json({ error: 'rule' });
      }),
    )
      .post('/orders/1/cancel')
      .set('Authorization', await auth())
      .set('Idempotency-Key', 'key-0001-abcd')
      .send({});
    expect(store.completed?.httpStatus).toBe(422);
  });
});

describe('rate limiting', () => {
  it('lets the limit through, then answers 429 with Retry-After and the RateLimit headers', async () => {
    const limiter = createRateLimiter(createMemoryRateLimitStore(), clock);
    const app = appWith((a) => {
      a.get('/x', limiter({ name: 'test', limit: 2, windowMs: 60_000 }), (_req, res) => {
        res.json({});
      });
    });
    expect((await request(app).get('/x')).headers['ratelimit-remaining']).toBe('1');
    expect((await request(app).get('/x')).status).toBe(200);
    const blocked = await request(app).get('/x');
    expect(blocked.status).toBe(429);
    expect(errorCode(blocked)).toBe('RATE_LIMITED');
    expect(blocked.headers['retry-after']).toBe('60');
    expect(blocked.headers['ratelimit-limit']).toBe('2');
  });

  it('starts a new window once the previous one elapsed', async () => {
    const limiter = createRateLimiter(createMemoryRateLimitStore(), clock);
    const app = appWith((a) => {
      a.get('/x', limiter({ name: 'window', limit: 1, windowMs: 1000 }), (_req, res) => {
        res.json({});
      });
    });
    expect((await request(app).get('/x')).status).toBe(200);
    expect((await request(app).get('/x')).status).toBe(429);
    nowMs += 1500;
    expect((await request(app).get('/x')).status).toBe(200);
  });

  it('counts each user on their own when the route is authenticated', async () => {
    const limiter = createRateLimiter(createMemoryRateLimitStore(), clock);
    const app = appWith((a) => {
      a.get(
        '/x',
        createAuthenticate(tokens, active),
        limiter({ name: 'users', limit: 1, windowMs: 60_000 }),
        (_req, res) => {
          res.json({});
        },
      );
    });
    const one = `Bearer ${await signAccess({ idUser: 1, role: 'Customer' })}`;
    const two = `Bearer ${await signAccess({ idUser: 2, role: 'Customer' })}`;
    expect((await request(app).get('/x').set('Authorization', one)).status).toBe(200);
    expect((await request(app).get('/x').set('Authorization', two)).status).toBe(200);
    expect((await request(app).get('/x').set('Authorization', one)).status).toBe(429);
  });

  it('defines the documented policies', () => {
    expect(POLICIES.checkoutConfirm.limit).toBe(5);
    expect(POLICIES.global.limit).toBe(300);
  });
});
