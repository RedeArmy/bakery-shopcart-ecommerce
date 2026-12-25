import type { Express } from 'express';
import { createAuditModule } from './modules/audit/index.js';
import { createDashboardModule } from './modules/dashboard/index.js';
import { createPaymentsModule } from './modules/payments/index.js';
import type { Env } from './platform/config/env.js';
import { createExecutor } from './platform/db/executor.js';
import { createSqlAccountState } from './platform/db/account-state.js';
import { createSqlIdempotencyStore } from './platform/db/idempotency-store.js';
import { createSqlJobs, createSqlProofKeys } from './platform/db/jobs-store.js';
import { createDatabase } from './platform/db/pool.js';
import type { Database } from './platform/db/pool.js';
import { createWarmUp } from './platform/db/warm-up.js';
import {
  REQUIRED_SCHEMA_VERSION,
  createSchemaVersionReader,
} from './platform/db/schema-version.js';
import { createApp } from './platform/http/app.js';
import { createAuthenticate, requireRole } from './platform/http/authentication.js';
import { createReadiness } from './platform/http/readiness.js';
import type { ReadinessReport } from './platform/http/readiness.js';
import type { RouteKit } from './platform/http/route-kit.js';
import { createIdempotency } from './platform/idempotency/idempotency.js';
import { buildJobs } from './platform/jobs/job-definitions.js';
import { createJobRunner } from './platform/jobs/job-runner.js';
import type { JobRunner } from './platform/jobs/job-runner.js';
import { createLogger } from './platform/logging/logger.js';
import type { Logger } from './platform/logging/logger.js';
import {
  POLICIES,
  createMemoryRateLimitStore,
  createRateLimiter,
} from './platform/rate-limit/rate-limit.js';
import { createTokenService } from './platform/security/tokens.js';
import { createLocalDiskStorage } from './platform/storage/local-disk-storage.js';
import { sweepOrphanFiles } from './platform/storage/orphan-sweep.js';
import { systemClock } from './platform/system-clock.js';

export interface Container {
  app: Express;
  logger: Logger;
  database: Database;
  /** La misma comprobación que usa /health/ready; main.ts la ejecuta al arrancar para dejar constancia en el registro */
  checkReadiness: () => Promise<ReadinessReport>;
  /** Calienta la base de datos; no falla nunca. La llama el gancho de conexión y main.ts la repite cada minuto */
  warmUp: () => Promise<void>;
  /** Trabajos de fondo; main.ts los arranca y los detiene en el apagado */
  jobs: JobRunner;
}

export interface ContainerOptions {
  /** Solo para las pruebas de integración, que repiten el alta de invitados más de cinco veces por minuto */
  disableRateLimit?: boolean;
}

/**
 * Único lugar donde se conectan las clases concretas (inyección de dependencias manual).
 * Construye la plataforma, el "kit" de rutas que comparten los módulos y monta cada módulo.
 */
export function buildContainer(env: Env, options: ContainerOptions = {}): Container {
  const logger = createLogger(env);
  // Cada vez que la base de datos se conecta (al arrancar y tras una caída) se calienta: la primera zona horaria de SQL Server
  // tarda segundos y no debe pagarla el primer cliente. El gancho llama a `warm` y no a la función: esta necesita la base
  let warm: () => Promise<void> = () => Promise.resolve();
  const database = createDatabase(env, {
    onConnected: () => {
      void warm();
    },
  });
  const warmUp = createWarmUp(database, logger);
  warm = warmUp;
  const checkReadiness = createReadiness({
    checkConnection: () => database.checkConnection(),
    readSchemaVersion: createSchemaVersionReader(database),
    requiredSchemaVersion: REQUIRED_SCHEMA_VERSION,
    logger,
  });

  const clock = systemClock;
  const execute = createExecutor(database);
  const tokens = createTokenService(
    { accessSecret: env.JWT_ACCESS_SECRET, previousAccessSecret: env.JWT_ACCESS_SECRET_PREVIOUS },
    clock,
  );
  const limiter = createRateLimiter(createMemoryRateLimitStore(), clock);
  const rateLimit: typeof limiter =
    options.disableRateLimit === true
      ? () => (_req, _res, next) => {
          next();
        }
      : limiter;

  const accounts = createSqlAccountState(execute);

  const kit: RouteKit = {
    execute,
    clock,
    authenticate: createAuthenticate(tokens, accounts),
    optionalAuthenticate: createAuthenticate(tokens, accounts, { optional: true }),
    rateLimit,
    idempotent: createIdempotency(createSqlIdempotencyStore(execute), logger),
    role: requireRole,
    proofMaxBytes: env.PAYMENT_PROOF_MAX_BYTES,
  };

  const proofStorage = createLocalDiskStorage(env.PAYMENT_PROOFS_DIR);
  const findUnreferenced = createSqlProofKeys(execute);
  const jobsPort = {
    ...createSqlJobs(execute),
    sweepOrphanProofs: () =>
      sweepOrphanFiles({ storage: proofStorage, findUnreferenced, now: clock.now() }),
  };

  const jobs = createJobRunner({
    jobs: buildJobs(jobsPort, {
      expireEverySeconds: env.JOB_EXPIRE_SECONDS,
      purgeEveryHours: env.JOB_PURGE_HOURS,
      reconcileEveryHours: env.JOB_RECONCILE_HOURS,
    }),
    logger,
    clock,
  });

  const routers = [
    createPaymentsModule(kit, proofStorage).router,
    createDashboardModule(kit).router,
    createAuditModule(kit, process.env['npm_package_version'] ?? 'unknown', () => jobs.status())
      .router,
  ];

  const app = createApp({
    env,
    logger,
    health: { checkReadiness },
    api: { routers, globalLimit: rateLimit(POLICIES.global) },
  });
  return { app, logger, database, checkReadiness, warmUp, jobs };
}
