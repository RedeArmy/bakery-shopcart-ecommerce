# ShopCart · Pastelería

🇬🇧 English version: [README.en.md](README.en.md)

Plataforma de comercio electrónico de nivel productivo para una pastelería, construida para el **Tech Challenge 360 · Reto ShopCart (Grupo Pentandra)**. Incluye catálogo, carrito, cupones, checkout con reserva de existencias durante 15 minutos, pago por **depósito bancario** simulado de punta a punta (comprobante, revisión, rechazo y reintento), pedidos y devoluciones, tablero de ventas y bitácora de auditoría.

**Stack:** SQL Server 2022 · **.NET 10 + EF Core** y, mientras dura la migración, Node 26 + Express con procedimientos almacenados · React 18 + TypeScript. El enunciado original exigía solo Express y procedimientos; el proyecto nació como ese reto y desde diciembre de 2026 es un proyecto personal.

**Estado:** el reto se entregó completo en noviembre de 2026. Ahora el backend se está moviendo a .NET, corte por corte; qué sirve cada uno está en [STATUS](docs/progress/STATUS.md) y lo que sigue en el [ROADMAP](docs/progress/ROADMAP.md).

## 1. El escenario

Una cadena de tiendas vende solo en sus puntos físicos y quiere vender en línea. Los clientes navegan el catálogo (pasteles, cupcakes, galletas, pan dulce, postres fríos y temporada), arman su carrito, aplican cupones, eligen dirección y fecha de entrega, pagan y siguen su pedido. El equipo interno prepara y despacha los pedidos, controla las existencias y analiza las ventas. Los montos son en quetzales y los precios publicados incluyen el IVA del 12 %.

El negocio tiene seis preocupaciones concretas y cada una tiene un mecanismo:

| Preocupación | Mecanismo |
|---|---|
| No vender la última unidad dos veces | `UPDATE` condicional atómico más `CHECK (ReservedStock <= OnHandStock)` |
| Respetar el precio que el cliente vio | Copia del precio en `OrderLines` y triggers de inmutabilidad |
| Sin pedidos ni cobros duplicados | `Idempotency-Key` más índices únicos |
| Ventas y abandonos sin reportes manuales | Vistas y funciones de tabla |
| Trazabilidad de cambios | `AuditLog` escrito dentro de cada procedimiento |
| Trazabilidad de inventario | Libro de movimientos con saldo resultante |

## 2. Cobertura de requisitos

Los nueve módulos del enunciado están construidos de punta a punta: la base de datos, el backend y su pantalla en el frontend. La columna de la tabla dice qué cubre la base de datos y el API; las pantallas por rol están en la sección 14.

| Requisito | Fase 1 (base de datos y API) | Dónde se resuelve |
|---|---|---|
| RF-01 Autenticación y roles | Completo | [Seguridad](docs/architecture/05-security.md) |
| RF-02 Catálogo | Completo | [Catálogo de procedimientos](docs/database/stored-procedure-catalogue.md) |
| RF-03 Inventario y kardex | Completo | [ADR-0007](docs/adr/0007-stock-reservation-as-expiring-counter.md) |
| RF-04 Carrito | Completo | [ADR-0013](docs/adr/0013-cart-with-absolute-quantities.md) |
| RF-05 Cupones | Completo | [Catálogo de procedimientos](docs/database/stored-procedure-catalogue.md) |
| RF-06 Checkout y pago | Completo (pago simulado) | [Pagos](docs/payments/overview.md) |
| RF-07 Pedidos y devoluciones | Completo | [Máquinas de estado](docs/architecture/04-state-machines.md) |
| RF-08 Tablero y reportes | Completo, con sus gráficas en el frontend | [ADR-0009](docs/adr/0009-definition-of-completed-order-for-reports.md) |
| RF-09 Bitácora | Completo | [Modelo de datos](docs/database/er-diagram.md) |

Los 21 criterios de aceptación del enunciado están en el [mapa de criterios](docs/quality/acceptance-criteria-map.md): para cada uno dice qué lo hace cumplir y qué prueba lo demuestra. Las pruebas son 170 de base de datos (tSQLt), 4 escenarios de concurrencia con conexiones reales, 5 flujos HTTP contra SQL Server y más de 550 pruebas unitarias.

## 3. Arquitectura

Dos monolitos modulares detrás del mismo nginx mientras dura la migración ([ADR-0032](docs/adr/0032-move-the-backend-to-dotnet-and-out-of-the-database.md)): el borde envía toda la API, los avisos y las sondas al backend .NET. Express sigue en el repositorio hasta que se retire, pero ya no recibe solicitudes.

```mermaid
flowchart LR
  B[Browser<br/>React 18] --> N[nginx<br/>limit_req]
  N --> F[frontend<br/>static files]
  N -->|/api, /webhooks, /health| D[dotnet-api<br/>ASP.NET Core]
  D -->|EF Core and SQL| DB[(SQL Server)]
  D --> V[(payment proofs volume)]
  M[db-migrate<br/>V/R/S runner] --> DB
```

**Cómo está organizado.** En .NET cada contexto de `dotnet/src/Contexts/` tiene un corte vertical por funcionalidad ([README de .NET](dotnet/README.md)). Express conserva su código, con la regla `presentation → application → domain ← infrastructure` que `dependency-cruiser` verifica en CI, hasta el paso que lo elimina.

Ejemplo, `POST /api/v1/orders/{id}/payment/attempts`: el corte `Features/CreateDepositAttempt` del contexto Payments toma el usuario del token y resume su llave de idempotencia, y `Infrastructure/DepositAttempts` abre el nuevo intento de pago en una sola transacción. Las reglas que protegen los datos siguen además en `CHECK`, índices únicos y triggers.

El contrato está en [docs/api/openapi/openapi.yaml](docs/api/openapi/openapi.yaml) y tiene **96 operaciones**:

| Módulo | Operaciones | Módulo | Operaciones |
|---|---|---|---|
| Autenticación | 9 | Pedidos | 8 |
| Catálogo (público y administración) | 15 | Pagos, depósitos y reembolsos | 16 |
| Carrito | 6 | Inventario | 3 |
| Direcciones | 3 | Cupones | 4 |
| Checkout | 3 | Usuarios | 2 |
| Bitácora y sistema | 3 | Tablero | 5 |
| Salud | 2 | Sucursales | 5 |
| Métodos de pago | 4 | | |

Más detalle en [docs/architecture](docs/architecture/01-system-overview.md) y en los diagramas [C4](docs/architecture/c4/context.md).

## 4. Decisiones técnicas

Las decisiones están registradas como [ADR](docs/adr/README.md). Las que dan forma a todo:

| Decisión | ADR |
|---|---|
| Monolito modular con cortes verticales | [0001](docs/adr/0001-modular-monolith-with-vertical-slices.md) |
| Las reglas críticas viven en procedimientos y `CHECK` (la 0032 la reemplaza en lo ya migrado) | [0002](docs/adr/0002-critical-rules-in-stored-procedures-and-checks.md) |
| Runner de migraciones propio, solo hacia adelante | [0003](docs/adr/0003-own-forward-only-migration-runner-in-node.md) |
| Idempotencia en dos niveles | [0004](docs/adr/0004-idempotency-at-two-levels.md) |
| El servidor nunca cobra tarjetas | [0005](docs/adr/0005-server-never-takes-cards.md) |
| El pedido nace en `PendingPayment` | [0014](docs/adr/0014-order-created-as-pending-payment.md) |
| Redondeo half-even y aritmética entera | [0019](docs/adr/0019-half-even-rounding-and-integer-arithmetic.md) |
| Importes como cadenas decimales en la API | [0020](docs/adr/0020-amounts-as-decimal-strings-in-the-api.md) |
| Inglés británico en todo, comentarios en español | [0024](docs/adr/0024-language-and-spelling-conventions.md) |
| El backend pasa a .NET y sale de la base de datos | [0032](docs/adr/0032-move-the-backend-to-dotnet-and-out-of-the-database.md) |
| La tarjeta, detrás de un interruptor | [0042](docs/adr/0042-card-payments-behind-a-switch-and-a-provider-port.md) |

## 5. Decisiones abiertas y supuestos

El enunciado deja algunas decisiones a propósito. Estas son las posturas tomadas; el registro completo está en [decision-log](docs/progress/decision-log.md) y [open-questions](docs/progress/open-questions.md).

| Tema | Qué se decidió |
|---|---|
| Formas de pago | **Depósito bancario** (comprobante, aprobación o rechazo y hasta tres intentos) y **efectivo** al recoger en sucursal. La tarjeta está construida y **apagada** por defecto; su adaptador real no se ha probado contra el proveedor |
| Existencias y reserva | Al iniciar el pago se reservan las unidades 15 minutos. El pedido se crea en una sola transacción que toma la reserva; el movimiento de salida del kardex se escribe cuando se aprueba el pago ([ADR-0007](docs/adr/0007-stock-reservation-as-expiring-counter.md)). Un pedido abandonado no deja ruido en el kardex |
| Devoluciones | Totales o parciales por línea, **varias por pedido**. Las registra el operador o el administrador; el cliente no. El enunciado no define un plazo de devolución y no se inventó uno |
| Cancelación | Mientras el pedido no se haya despachado. Libera la reserva o devuelve las unidades al kardex y deja un reembolso pendiente |
| IVA | 12 % incluido en el precio; cada pedido guarda la base imponible y el IVA |
| Zona horaria | Guatemala (UTC-6). Los reportes agrupan por la fecha de pago en hora local |
| Cuentas de personal | No se crean por la API: se siembran. El registro público solo crea clientes, para que un error no pueda crear un administrador |
| Sesión | Access token JWT de 15 minutos; refresh token opaco con rotación y detección de reutilización, entregado en una cookie `HttpOnly; SameSite=Strict` (el cuerpo lo repite para Postman); bloqueo progresivo de la cuenta |
| Dinero | `DECIMAL(18,2)` en tablas, `BIGINT` en centavos en los cálculos, redondeo half-even una sola vez y cadenas decimales en la API |

**Estándar de nomenclatura.** El enunciado define el formato (`SP_Módulo_Proceso`, `VW_`, `FU_`, llaves `ID<Entidad>`, primera letra de cada palabra en mayúscula) y da ejemplos en español, como `SP_Pedidos_CrearPedido`. Se cumple el formato en todos los objetos, y los nombres están en inglés británico por decisión del equipo ([ADR-0024](docs/adr/0024-language-and-spelling-conventions.md)): `SP_Payments_ConfirmPayment`, `IDProduct`. El [glosario](docs/glossary.md) da la equivalencia de cada término del enunciado.

## 6. Modelo de datos y ciclo de vida

El diagrama completo y el orden de migraciones están en [docs/database/er-diagram.md](docs/database/er-diagram.md). La base tiene 42 tablas, 14 procedimientos almacenados, 8 funciones de tabla, 6 vistas y 11 triggers. Resumen de las relaciones principales:

```mermaid
erDiagram
  Users ||--o{ Orders : places
  Orders ||--o{ OrderLines : contains
  Orders ||--o{ Payments : "is paid with"
  Payments ||--o{ PaymentProofs : supports
  Variants ||--o{ OrderLines : "is sold as"
  Variants ||--o{ InventoryMovements : ledger
  Orders ||--o{ FinancialMovements : "money ledger"
```

Ciclo de vida del pedido (el del pago está en [docs/architecture/04-state-machines.md](docs/architecture/04-state-machines.md)). Las transiciones permitidas son filas de la tabla `OrderStatusTransitions`: un trigger rechaza cualquier otra, aunque falle el backend. Varias devoluciones parciales dejan el pedido en `PartiallyReturned`; cuando ya no queda nada por devolver pasa a `Returned`.

```mermaid
stateDiagram-v2
  [*] --> PendingPayment
  PendingPayment --> Paid
  PendingPayment --> Cancelled
  Paid --> InPreparation
  Paid --> Cancelled
  InPreparation --> Dispatched
  InPreparation --> Cancelled
  Dispatched --> Delivered
  Delivered --> PartiallyReturned
  Delivered --> Returned
  PartiallyReturned --> PartiallyReturned
  PartiallyReturned --> Returned
```

## 7. Inicio rápido: de cero a una prueba completa

Siga los pasos en orden. Todo el recorrido toma unos 15 minutos la primera vez, casi todo construyendo las imágenes.

**1. Requisitos.** Node.js 26, Git y Docker: Docker Desktop abierto (Windows con WSL2) o Docker Engine con el plugin compose (Linux). Compruébelos:

```bash
node -v
docker info
```

**2. Descargar e instalar.**

```bash
git clone https://github.com/RedeArmy/bakery-shopcart-ecommerce.git
cd bakery-shopcart-ecommerce
npm ci
```

Si `npm` no funciona en PowerShell de Windows (por ejemplo, «la ejecución de scripts está deshabilitada»), use `npm.cmd` y `npx.cmd` en lugar de `npm` y `npx` en todos los comandos de esta guía, por ejemplo `npm.cmd ci` y `npm.cmd run up`; o use Git Bash, donde `npm` funciona sin cambios.

**3. Levantar el entorno.**

```bash
npm run up
```

Crea `.env` con secretos locales generados si no existe, construye las imágenes, aplica las migraciones y las semillas (incluidas las cuentas de prueba) y espera a que los servicios estén saludables. Los servicios son `db`, `db-migrate`, `backend`, `frontend` y `nginx`.

**4. Comprobar que está vivo.** Abra estas direcciones en el navegador:

| Dirección | Respuesta esperada |
|---|---|
| `http://localhost:8080/health/ready` | 200: la base de datos responde y el esquema está al día |
| `http://localhost:8080/api/v1/categories` | 200: las 6 categorías del catálogo de demostración |
| `http://localhost:8080/` | La tienda, con el catálogo de demostración |

`/api/v1` por sí sola no existe y responde 404 `ROUTE_NOT_FOUND`: la API tiene solo rutas concretas.

**5. Obtener las contraseñas.** Abra el archivo `.env` de la raíz y copie `SEED_ADMIN_PASSWORD`, `SEED_OPERATOR_PASSWORD` y `SEED_CUSTOMER_PASSWORD`. Se generan al azar en cada equipo y no están en el repositorio ([credenciales](#10-credenciales-de-prueba)).

**6. Entrar a la aplicación.** Abra `http://localhost:8080/` y pulse **Iniciar sesión**. Con cada cuenta se ve algo distinto:

| Cuenta | Qué se ve |
|---|---|
| Sin iniciar sesión (visitante) | La tienda: catálogo, carrito y compra como invitado |
| `customer1@shopcart.test` o `customer2@shopcart.test` | La tienda con sus pedidos, su perfil y el pago de cada pedido |
| `operator@shopcart.test` | El panel del personal en `/admin`: pedidos, cobros en efectivo, depósitos e inventario |
| `admin@shopcart.test` | Todo lo anterior más usuarios, catálogos, cupones, reembolsos, sucursales, métodos de pago y bitácora |

**7. Comprobar que la semilla dejó los datos de prueba.** `npm run up` carga cuatro cuentas, el catálogo de demostración y los datos para probar el flujo completo. Compruébelo con el resumen que escribe el paso `db-migrate`:

```bash
docker compose logs db-migrate --tail 6
```

Debe terminar con estas dos líneas (los números son los de la entrega):

```text
Demo accounts created: admin@shopcart.test, operator@shopcart.test, customer1@shopcart.test, customer2@shopcart.test.
Demo catalogue created: 6 categories, 60 products, 98 variants (6070 units), 4 coupons, 2 bank accounts, 2 branches.
```

| Dato | Qué hay | Para probar |
|---|---|---|
| Usuarios | 1 administrador, 1 operador y 2 clientes | Acceso por rol y compra como cliente |
| Categorías | Pasteles, Cupcakes, Galletas, Pan dulce, Postres fríos y Temporada | Filtro del catálogo y mantenimiento de categorías |
| Productos | 60 productos con 98 variantes (tamaños y sabores) y 6 070 unidades en existencia | Búsqueda, carrito, reserva de existencias y productos por encargo |
| Cupones | `WELCOME10` (10 %, una vez por cliente), `CAKES25` (Q25), `SOLDOUT` (agotado) y `EXPIRED` (vencido) | Cupón válido y los mensajes de agotado y vencido |
| Sucursales | Sucursal Centro y Sucursal Zona 10 | Recoger en sucursal y cobro en efectivo |
| Cuentas bancarias | 2 cuentas de «Banco de Ejemplo» | Pago por depósito con comprobante |

También puede verlo sin abrir el navegador:

```bash
curl http://localhost:8080/api/v1/categories
curl "http://localhost:8080/api/v1/products?size=5"
curl http://localhost:8080/api/v1/branches
```

**8. Recorrer el flujo completo.** Como cliente: elija un producto, agréguelo al carrito, aplique `WELCOME10`, pague por depósito y suba el comprobante. Como operador o administrador: abra **Depósitos**, apruebe el comprobante y avance el pedido de estado (preparación, despacho, entrega). El administrador puede además cancelar un pedido pagado y procesar su reembolso. Los 18 recorridos de navegador que lo comprueban se ejecutan con `npx playwright install chromium` y después `npm run test:e2e`, con `E2E_ADMIN_PASSWORD` igual a `SEED_ADMIN_PASSWORD` del `.env`.

**9. Probar con Postman.** La carpeta [docs/api/postman](docs/api/postman/README.md) trae la colección en español, la misma en inglés y un entorno:

1. En Postman, importe `ShopCart.postman_collection.es.json` y `ShopCart.local.postman_environment.json`.
2. Elija el entorno **ShopCart · local** y pegue las dos contraseñas en la columna **Current value** de `adminPassword` y `customerPassword`.
3. Abra la colección, pulse **Run** y deje el orden de las carpetas. Resultado esperado: 38 peticiones, 66 aserciones, 0 fallos.

Cada ejecución crea sus propios datos, así que se puede repetir; espere un minuto entre ejecuciones porque el inicio de sesión admite cinco intentos por minuto.

**10. O desde una terminal**, sin Postman (unos 50 segundos; para la colección en español cambie el archivo por `ShopCart.postman_collection.es.json`):

```bash
npx newman run docs/api/postman/ShopCart.postman_collection.json -e docs/api/postman/ShopCart.local.postman_environment.json --env-var "adminPassword=<SEED_ADMIN_PASSWORD>" --env-var "customerPassword=<SEED_CUSTOMER_PASSWORD>"
```

**11. Detener.**

```bash
npm run down
```

Para empezar de cero, incluida la base de datos, use `docker compose down --volumes`, borre `.env` y repita desde el paso 3. Perfiles opcionales: `quality` (SonarQube) y `observability`. Más ayuda en el [runbook](docs/operations/runbook.md) y en [Windows y Linux](docs/operations/environment-windows-linux.md).

| Si ve esto | Qué significa y cómo se arregla |
|---|---|
| `db` queda «unhealthy» y el log dice `Login failed for user 'sa'` | Un volumen de una ejecución anterior guarda otra contraseña. Ejecute `docker compose down --volumes` y vuelva al paso 3 |
| `429 Too Many Requests` al iniciar sesión | Se usaron los cinco intentos por minuto. Espere un minuto |
| `401` al iniciar sesión como administrador | La contraseña pegada no es la del `.env` actual |
| `503` en `/health/ready` | Las migraciones no han terminado. Revise `docker compose logs db-migrate` |
| El puerto 8080 está ocupado | Cambie `EDGE_PORT` en `.env` y `baseUrl` en el entorno de Postman |
| Error de collation o `SERVER_SHUT_DOWN` | Volumen antiguo: `docker compose down --volumes` |

## 8. Cómo verificar la entrega

**Con la colección de Postman.** Las 38 peticiones son las mínimas que prueban la entrega, y la primera carpeta que importa es la de **autenticación**: registra un cliente, inicia sesión, lee el perfil, rechaza un token ausente y una contraseña incorrecta, y comprueba la rotación del refresh token. Las demás recorren el catálogo, el carrito, los cupones, el checkout con su idempotencia, la propiedad de los datos, el ciclo de vida del pedido y la bitácora. La tabla de qué prueba cada carpeta está en el [README de Postman](docs/api/postman/README.md) y el mapa de cada criterio de la prueba en el [mapa de criterios de aceptación](docs/quality/acceptance-criteria-map.md). Para explorar las 96 operaciones, importe `docs/api/openapi/openapi.yaml` en Postman: genera una petición por operación.

**Con las pruebas automáticas.** Las pruebas de base de datos y de concurrencia corren contra un SQL Server desechable:

| Qué se prueba | Comando |
|---|---|
| Unitarias del backend, del runner y de los scripts | `npm test` |
| 170 pruebas de base de datos (tSQLt) | `npm run sql:test:up` y después `npm run sql:test` |
| 4 escenarios de concurrencia con conexiones reales | `npm run sql:concurrency` |
| Flujos HTTP contra SQL Server (5) | `npm run test:integration -w backend`, con el servidor de pruebas migrado ([comandos](docs/quality/sql-testing-tsqlt.md#concurrency-http-and-performance-suites)) |
| Cobertura de procedimientos por pruebas (14 de 14) | `npm run sql:coverage` |
| Tiempos de listados y reportes con 50 000 pedidos | `npm run sql:bench` |

## 9. Comandos

| Comando | Qué hace |
|---|---|
| `npm run up` / `down` / `logs` | Levanta, detiene y sigue los logs del entorno |
| `npm run lint` | ESLint, Prettier, cspell, ortografía británica, sincronía de README y nombres SQL |
| `npm run typecheck` | Verificación de tipos |
| `npm test` | Pruebas unitarias de todos los paquetes |
| `npm run arch:check` | Reglas de dependencias y su autoprueba |
| `npm run db:migrate` / `db:verify` / `seed` | Migraciones, verificación de deriva y cuentas de demostración |
| `npm run sql:lint` / `sql:test` / `sql:coverage` | Lint SQL, pruebas tSQLt y cobertura de procedimientos |
| `npm run sql:test:up` / `sql:test:down` | Levanta y apaga el SQL Server desechable de las pruebas |
| `npm run sql:concurrency` / `sql:bench` | Escenarios de concurrencia y banco de rendimiento |
| `npm run api:generate` / `api:check` | Genera el cliente TypeScript del frontend desde OpenAPI y comprueba que no quedó desactualizado |

## 10. Credenciales de prueba

Las cuentas de prueba las crea el paso de semilla de `db-migrate` cuando `SEED_DEMO_DATA` es `true`, que es lo que deja `npm run up`. Los correos usan el dominio reservado `.test` y no son secretos:

| Rol | Correo |
|---|---|
| Administrador | `admin@shopcart.test` |
| Operador | `operator@shopcart.test` |
| Cliente | `customer1@shopcart.test` y `customer2@shopcart.test` |

Las contraseñas **no están en el repositorio**: `npm run up` las genera al azar en su archivo `.env` local, en las variables `SEED_ADMIN_PASSWORD`, `SEED_OPERATOR_PASSWORD` y `SEED_CUSTOMER_PASSWORD` (los dos clientes comparten la última), y la base de datos solo guarda su hash argon2id. Para obtener contraseñas nuevas, detenga el entorno con `docker compose down --volumes`, borre `.env` y ejecute `npm run up` otra vez. Más detalle en [docs/operations/test-accounts.md](docs/operations/test-accounts.md).

## 11. Pagos

Los pagos son por **depósito bancario**, **efectivo** al recoger o **tarjeta**. En el depósito, que se simula de punta a punta, el cliente confirma el pedido y elige una cuenta bancaria; tiene una ventana para pagar y sube el comprobante (JPEG, PNG o PDF de hasta 5 MB, validado por sus bytes iniciales). El pago pasa por estos estados:

| Estado del pago | Qué significa |
|---|---|
| `Pending` | Esperando el comprobante |
| `UnderReview` | Comprobante recibido; el personal lo revisa |
| `Approved` | **Éxito:** el pedido pasa a `Paid` y la existencia sale del kardex |
| `Rejected` | **Rechazo:** con motivo; el cliente puede abrir otro intento, hasta tres |
| `Expired` | La ventana terminó sin pago: el pedido se cancela y la reserva se libera sola |

La regla de cuándo se ofrece cada método está en [payments/availability-rule](docs/payments/availability-rule.md) y el flujo del depósito en [payments/bank-deposit](docs/payments/bank-deposit.md). La tarjeta está apagada salvo que el despliegue la encienda con `CARD_PAYMENTS_ENABLED` y un proveedor (simulador o Recurrente, este solo con llaves de prueba); ver [pagos con tarjeta](docs/payments/recurrente.md).

## 12. Mapa del repositorio

| Ruta | Contenido |
|---|---|
| `dotnet/` | Backend .NET 10: un corte vertical por funcionalidad, con sus pruebas |
| `backend/` | API Express + TypeScript, con lo que aún no se ha migrado |
| `frontend/` | React 18 + Vite + Tailwind |
| `db/` | Migraciones `V`, objetos `R`, semillas `S`, pruebas tSQLt, banco de rendimiento, lint y runner |
| `docker/`, `docker-compose.yml` | nginx, inicialización de SQL Server y perfiles |
| `docs/` | ADR, arquitectura, base de datos, API (con la colección de Postman), pagos, calidad, operación y avance |
| `tools/` | Scripts de verificación |

## 13. Documentación

Índice completo en [docs/README.md](docs/README.md). Contrato de la API en [docs/api/openapi/openapi.yaml](docs/api/openapi/openapi.yaml). Mapa de criterios de aceptación en [docs/quality/acceptance-criteria-map.md](docs/quality/acceptance-criteria-map.md). Rendimiento de la base de datos en [docs/operations/performance.md](docs/operations/performance.md). Guía de colaboración en [CONTRIBUTING.md](CONTRIBUTING.md) y política de seguridad en [SECURITY.md](SECURITY.md).

## 14. Estado del proyecto

**El reto** (base de datos, backend y frontend) está completo: el [mapa de criterios](docs/quality/acceptance-criteria-map.md) dice qué demuestra cada uno. **La migración a .NET** ya cubre la identidad, el catálogo, el carrito, el checkout, los pedidos, todos los pagos y las lecturas del tablero; la exportación del tablero y el estado del sistema, lo último que respondía Express, también, y falta retirar su código. El detalle está en [STATUS](docs/progress/STATUS.md) y el orden de lo que falta en el [ROADMAP](docs/progress/ROADMAP.md). La base lleva 77 migraciones.

**Datos de demostración.** Al levantar el entorno existen las cuatro cuentas de prueba y una tienda pequeña: 60 productos en 6 categorías (98 variantes y 6 070 unidades, tres agotadas a propósito; las bolsas de 6 y las docenas del pan dulce comparten una existencia en unidades), los cupones `WELCOME10`, `CAKES25`, `SOLDOUT` y `EXPIRED`, dos cuentas bancarias ficticias y dos sucursales para recoger pedidos. ([detalle y cómo ver cada mensaje de cupón](docs/operations/demo-data.md)).

**Limitaciones conocidas.** La pantalla de edición de un producto no envía la versión de la fila, así que dos administradores a la vez se pisan; un producto desactivado no tiene una operación para reactivarlo; la lista de reembolsos llega entera (hasta 100) y no se pagina; las unidades por paquete de un empaque no se editan; las cuentas de invitado se acumulan sin una regla de retención; el tablero no se actualiza en tiempo real; y los límites de tasa se llevan en la memoria de cada proceso.
