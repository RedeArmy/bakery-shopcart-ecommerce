// Arranca la API real sin el limitador de peticiones, solo para medir latencias (tools/scripts/baseline/measure-api.ts).
// El limitador permite 5 inicios de sesión por minuto: con él se mediría el límite y no el servicio. No es un punto de entrada
// de producción (la compilación solo incluye src) y no arranca los trabajos periódicos, para que no compitan con la medición.
import { buildContainer } from '../../src/composition-root.js';
import { loadEnv } from '../../src/platform/config/env.js';

const env = loadEnv();
const { app, logger } = buildContainer(env, { disableRateLimit: true });

app.listen(env.PORT, () => {
  logger.info(
    { port: env.PORT },
    'ShopCart API listening without rate limiting (measurement only)',
  );
});
