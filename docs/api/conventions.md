# API conventions

The contract is [`openapi/openapi.yaml`](openapi/openapi.yaml) and it is written first ([ADR-0011](../adr/0011-contract-first-openapi.md)). Requests and responses are validated against it at runtime, Schemathesis exercises it in CI, and the frontend client is generated from it with `openapi-typescript`.

## Basics

- Base path `/api/v1`; plural kebab-case resources (`/api/v1/orders`, `/api/v1/checkout/confirm`).
- JSON fields are `camelCase`; timestamps are ISO-8601 UTC.
- Business messages are never user-facing Spanish copy: the frontend maps `error.code` to Spanish text.

## Money as strings

Amounts are never JSON numbers. They use the `Money` schema: `{ "amount": "145.00", "currency": "GTQ" }`, pattern `^\d{1,16}\.\d{2}$` ([ADR-0020](../adr/0020-amounts-as-decimal-strings-in-the-api.md)). Clients send identifiers, not amounts: the database calculates every total.

## Error format

```json
{ "error": { "code": "INSUFFICIENT_STOCK", "message": "One or more units are no longer available", "details": null, "requestId": "7c1e…" } }
```

HTTP codes: 400 validation or missing key, 401 missing or expired token, 403 insufficient role, 404 missing or not yours, 409 conflict (inventory, coupon, request in progress, reference already used), 413 file too large, 415 file type not allowed, 422 business rule or reused key, 429 rate limit, 502 gateway.

### Error codes

| Code | HTTP | Meaning |
|---|---|---|
| `VALIDATION_ERROR` | 400 | A request failed schema validation (`details` lists the issues) |
| `INVALID_JSON` | 400 | Malformed JSON body |
| `UNAUTHENTICATED` | 401 | The request has no access token |
| `TOKEN_INVALID` | 401 | The access token is invalid or expired |
| `FORBIDDEN` | 403 | The role is not allowed to do this |
| `CART_TOKEN_REQUIRED` | 400 | A cart change without a session or an `X-Cart-Token` header |
| `CART_TOKEN_INVALID` | 400 | The `X-Cart-Token` header is not a UUID |
| `CART_EMPTY` | 422 | Checkout was started with an empty cart |
| `CART_HAS_UNAVAILABLE_LINES` | 409 | A line of the cart can no longer be bought |
| `NO_PENDING_DEPOSIT` | 422 | A proof was sent for an order with no deposit waiting for it |
| `INVALID_CREDENTIALS` | 401 | Wrong email or password (the same answer for an unknown email) |
| `ACCOUNT_LOCKED` | 423 | Too many failed attempts; `details.lockedUntil` says until when |
| `ACCOUNT_DISABLED` | 403 | The account was deactivated |
| `EMAIL_ALREADY_REGISTERED` | 409 | The email already has an account |
| `EMAIL_BELONGS_TO_ACCOUNT` | 409 | A guest gave the email of a registered account; that shopper must sign in |
| `ACCOUNT_REQUIRED` | 422 | A visitor or a guest asked for a coupon, a made-to-order product (`leadTimeDays` above 0) or a personalisation, which need a registered account |
| `GUEST_CONTACT_REQUIRED` | 422 | A guest tried to create an order without giving a contact email |
| `REFRESH_TOKEN_INVALID` | 401 | The refresh token is unknown, expired or its account is inactive |
| `REFRESH_TOKEN_REUSED` | 401 | A rotated refresh token was presented again; its whole family is revoked |
| `IDEMPOTENCY_KEY_INVALID` | 400 | The key does not have 8 to 64 letters, digits, hyphens or underscores |
| `IDEMPOTENCY_SCOPE_MISSING` | 400 | An idempotent request without a session or a guest cart token |
| `IDEMPOTENCY_KEY_REQUIRED` | 400 | A mutating endpoint was called without `Idempotency-Key` |
| `INVALID_AMOUNT` | 400 | Amount does not match `^\d{1,16}\.\d{2}$` |
| `NOT_FOUND` | 404 | Does not exist, or belongs to someone else |
| `ROUTE_NOT_FOUND` | 404 | Unknown route |
| `INSUFFICIENT_STOCK` | 409 | The requested quantity exceeds the stock available (cart), or one or more units are no longer available (checkout) |
| `COUPON_EXHAUSTED` | 409 | Usage limit reached |
| `RESERVATION_EXPIRED` | 409 | The 15-minute reservation elapsed |
| `REQUEST_IN_PROGRESS` | 409 | Same idempotency key still being processed (`Retry-After`) |
| `DEPOSIT_DATE_INVALID` | 422 | The deposit date is before the day of the order or after today, both in Guatemala |
| `UNKNOWN_BANK` | 422 | A new bank account, or a new name, is not in the list of banks |
| `BANK_ACCOUNT_REMOVED` | 409 | The repeated account is deactivated: reactivate it |
| `BANK_ACCOUNT_REQUIRED` | 422 | A proof does not say which account received the deposit and there are active accounts |
| `REFERENCE_ALREADY_USED` | 409 | The bank reference backs another live payment |
| `PAYMENT_METHOD_UNAVAILABLE` | 422 | The method is not offered (for example `CARD` without credentials) |
| `DEPOSIT_UNAVAILABLE_FOR_DATE` | 422 | Fewer than `MinDepositHours` remain before delivery |
| `PAYMENT_PROOF_REUSED` | 422 | The file hash is already in another payment |
| `AMOUNT_MISMATCH` | 422 | The received amount differs from the order total |
| `COUPON_EXPIRED` | 422 | The coupon is outside its validity dates |
| `COUPON_MINIMUM_NOT_MET` | 422 | The cart is below the coupon minimum |
| `COUPON_NOT_FOUND` | 404 | The code does not exist |
| `COUPON_INACTIVE` | 422 | The coupon was withdrawn |
| `COUPON_NOT_STARTED` | 422 | The coupon is not valid yet |
| `COUPON_ALREADY_USED` | 422 | The customer already used the coupon the allowed number of times |
| `COUPON_NOT_APPLICABLE` | 422 | No item of the cart is covered by the coupon |
| `INVALID_STATE_TRANSITION` | 422 | The order or payment transition is not allowed |
| `RETURN_QUANTITY_EXCEEDED` | 422 | More units than were sold on the line |
| `IDEMPOTENCY_KEY_REUSED` | 422 | The key was used with a different body |
| `IDEMPOTENCY_KEY_IN_USE` | 409 | The key was already used to create another order |
| `DELIVERY_DATE_TOO_SOON` | 422 | The delivery date is earlier than the lead time of the products allows |
| `DELIVERY_DATE_TOO_FAR` | 422 | The delivery date is more than `MaxDeliveryDaysAhead` days after the earliest one |
| `DELIVERY_DATE_CLOSED` | 422 | The delivery date is a closed day of the week or a closed date |
| `DELIVERY_DATE_FULL` | 422 | The delivery date already has `MaxOrdersPerDay` orders |
| `CASH_ORDERS_LIMIT` | 422 | The person has `MaxOpenCashOrders` unpaid cash orders, or the address reached its daily cap |
| `CASH_UNITS_LIMIT` | 422 | The unpaid cash orders of the person, with this one, would hold more than `MaxCashOrderUnits` units |
| `CASH_DATE_TOO_FAR` | 422 | A cash order is dated more than `MaxCashDaysAhead` days after the earliest date |
| `DEPOSIT_ATTEMPTS_EXCEEDED` | 422 | The order used all its deposit attempts |
| `PAYLOAD_TOO_LARGE` | 413 | File over 5 MB |
| `UNSUPPORTED_FILE_TYPE` | 415 | Magic bytes are not JPEG, PNG or PDF |
| `RATE_LIMITED` | 429 | Too many requests |
| `GATEWAY_ERROR` | 502 | The card gateway failed |
| `WEBHOOK_EXPIRED` | 400 | Webhook timestamp outside the tolerance |
| `WEBHOOK_SIGNATURE_INVALID` | 401 | Svix signature does not verify |
| `INTERNAL_ERROR` | 500 | Unexpected failure (only logged with the request id) |

Where a route is served through a stored procedure, its `THROW` codes 50400, 50404, 50409 and 50422 map to 400, 404, 409 and 422. When a procedure starts its message with a stable code (`COUPON_EXPIRED: ...`), that code becomes the `code` of the response and the rest becomes the `message`. The Spanish names in the design map to these codes in the [glossary](../glossary.md).

## Idempotency

| Operation | Rule |
|---|---|
| `POST`/`PATCH` that mutate state, money or inventory (checkout confirm, orders, returns, adjustments and entries, coupons, status change, **proof upload, approve, reject**, register) | `Idempotency-Key` **required**; without it, 400 |
| `PUT`/`DELETE` | Optional (idempotent by semantics); honoured if present |
| Cart | No key: **absolute quantities** (`PUT /cart/items/{variantId}`) |
| `POST /orders/{id}/payment/verify` (Phase 2) | No key: idempotent by design |
| `POST /webhooks/recurrente` (Phase 2) | `svix-id` with `UNIQUE (Provider, MessageID)` |
| `/auth/login`, `/auth/refresh`, `/auth/logout` | Excluded: refresh uses rotation and reuse detection; login uses rate limiting and lockout |
| `POST /auth/guest` | Excluded: it returns a token, and replaying a stored response would keep it in clear in the idempotency store. `POST /auth/guest` is rate limited like sign in |

How it works: the key scope is `(Scope, Method, Route, Key)`. Before the operation runs, `SP_Idempotency_Begin` inserts atomically against a unique key.

| Outcome | Response |
|---|---|
| New key | Runs the operation |
| Already completed | The **same stored response** with `Idempotent-Replayed: true` |
| In progress | 409 with `Retry-After` |
| Same key, different body hash | 422 |

2xx and deterministic 4xx are stored; **5xx are not**, so they can be retried. A request in progress for over 60 s is considered abandoned. Keys expire after 24 h and a job purges them. For multipart proofs, the hash covers the text fields plus the file SHA-256.

## Pagination, sorting and filtering

Server-side only: `page` (from 1), `size` (default 20, maximum 100), `sort` (`field` or `-field`). Lists return `{ items, page, size, total }`. `OFFSET … FETCH` with a deterministic `ORDER BY` in the procedure.

## Caching

Every response is `no-store`, except the public reads of the catalogue (`/categories`, `/products`, `/products/{id}` and `/sitemap.xml`). Those carry `Cache-Control: no-cache` and an `ETag`: a client keeps the body and asks again with `If-None-Match`, and gets a 304 while nothing changed. The API keeps each answer for `CATALOGUE_CACHE_SECONDS` (15). A change made in the panel empties it at once on that instance; the stock that orders and the inventory move shows up at most that time later, and the checkout reads it again.

## Rate limiting

Responses answer **429** with the standard error, `Retry-After` and `RateLimit-Limit`, `RateLimit-Remaining`, `RateLimit-Reset`. The key is the `IDUser` when authenticated, else the IP. `/health/*` is exempt. The limits of `login`, `register`, the guest session, order tracking, `checkout/confirm`, proof upload and card checkout are shared by every replica; the rest are counted by each one ([ADR-0010](../adr/0010-layered-rate-limiting.md)).

| Group | Key | Limit |
|---|---|---|
| Global | IP | 300 / min |
| `login`, `register` | IP + email | 5 / min and progressive lockout |
| `refresh` | IP | 20 / min |
| Public catalogue | IP | 120 / min (applied by the .NET backend, same headers as the rest) |
| `GET /checkout/payment-methods` | IP | 120 / min |
| Cart | Account or guest token, and three times that for the address of guest tokens | 60 / min |
| Carts opened by visitors (`PUT /cart/items/{variantId}` without a cart) | IP, shared by every replica | 60 / hour (`CART_CREATIONS_PER_HOUR`) |
| Authenticated writes | IDUser | 60 / min |
| `checkout/confirm` | IDUser | 5 / min |
| Proof upload | IDUser | 5 / min |
| Proof download | IDUser | 30 / min |
| `approve`, `reject` | IDUser | 60 / min |
| `POST /webhooks/recurrente` (Phase 2) | IP | 120 / min (authenticity comes from the signature) |
| `POST …/payment/verify` (Phase 2) | IDUser | 10 / min |
| Dashboard and audit log | IDUser | 30 / min |

## Route index

| Method and route | Role | Phase | Notes |
|---|---|---|---|
| `POST /auth/register`, `/auth/login`, `/auth/refresh`, `/auth/logout` | Public | 1 | Rate limited; refresh rotates |
| `POST /auth/guest` | Public | 1 | Creates a guest account and signs it in (ADR-0027). Rate limited like sign in; sets the refresh cookie |
| `PUT /auth/guest/contact` | Guest | 1 | Saves the name, email and phone; `EMAIL_BELONGS_TO_ACCOUNT` for a registered email |
| `GET /categories`, `GET /products?q=&category=&min=&max=&available=&sort=&page=&size=`, `GET /products/{id}` | Public | 1 | Server-side pagination |
| `POST/PUT/DELETE /admin/categories`, `/admin/products`, `/admin/variants` | Administrator | 1 | `DELETE` deactivates when sales exist |
| `PATCH /admin/variants/{id}/price` | Administrator | 1 | Idempotency-Key; audited |
| `GET /admin/inventory/ledger?variant=` | Operator, Administrator | 1 | Read only |
| `POST /admin/inventory/entries`, `POST /admin/inventory/adjustments` | Operator, Administrator | 1 | Reason required; Idempotency-Key. The operator manages the inventory (RF-01). The .NET backend checks again that the account is still active staff |
| `GET /cart`, `PUT /cart/items/{variantId}`, `DELETE /cart/items/{variantId}` | Public (guest token) or Customer | 1 | Absolute quantity; `X-Cart-Token` for guests |
| `POST /cart/coupon`, `DELETE /cart/coupon` | Customer | 1 | One coupon per order |
| `POST /cart/merge` | Customer | 1 | Gives the visitor cart (`guestToken`) to the signed-in customer; repeating it changes nothing |
| `GET/POST/PUT /addresses` | Customer | 1 | Own addresses only |
| `GET /checkout/payment-methods?deliveryDate=` | Customer | 1 | Only what is available |
| `POST /checkout/start` | Customer | 1 | 15-minute reservation |
| `POST /checkout/confirm` | Customer | 1 | **Idempotency-Key required.** Creates the `PendingPayment` order; returns bank details and deadline, or `checkoutUrl` (card, Phase 2) |
| `GET /orders`, `GET /orders/{id}` | Customer | 1 | Always filtered by the token's `IDUser` |
| `GET /orders/{id}/payment` | Customer | 1 | Status, attempts, rejection reason, deadline |
| `POST /orders/{id}/payment/attempts` | Customer | 1 | Opens another deposit attempt after a rejection. Idempotency-Key |
| `POST /orders/{id}/payment/proofs` | Customer | 1 | `multipart/form-data`: `referenceNumber`, `depositDate`, `depositedAmount`, `file`. Idempotency-Key |
| `GET /orders/{id}/payment/proofs/{proofId}` | Customer | 1 | Authenticated download |
| `POST /orders/{id}/cancel` | Customer, Operator | 1 | Idempotency-Key |
| `POST /orders/{id}/payment/checkout` | Customer | 2 | Creates the card checkout of the order, when the card is on |
| `POST /orders/{id}/payment/verify` | Customer | 2 | Asks the provider after the customer returns |
| `POST /webhooks/recurrente` | Public (Svix signature) | 2 | No JWT or Idempotency-Key (uses `svix-id`) |
| `GET /admin/orders?status=&search=&from=&to=&page=`, `GET /admin/orders/{id}`, `GET /admin/orders/{id}/payment` | Operator, Administrator | 1 | `search` is the order number or the customer email |
| `PATCH /admin/orders/{id}/status`, `POST /admin/orders/{id}/returns` | Operator, Administrator | 1 | Idempotency-Key |
| `GET /admin/payments/deposits?status=&from=&to=&search=&page=` | Operator, Administrator | 1 | Review queue, server-side pagination; `search` is a literal text looked for in the order number and in the name and email of the customer |
| `GET /admin/payments/cash?status=&search=&page=` | Operator, Administrator | 1 | Cash payments (`Pending` by default, the ones that expire first at the top, `Approved`, `Expired`), for the person who collects them in the branch; same `search` |
| `GET /admin/payments/{id}/proofs/{proofId}` | Operator, Administrator | 1 | Download |
| `POST /admin/payments/{id}/approve`, `POST /admin/payments/{id}/reject` | Operator, Administrator | 1 | `reject` requires `{ reason }`. Idempotency-Key |
| `POST /admin/payments/{id}/confirm-cash` | Operator, Administrator | 1 | The cash was collected in the branch: the order becomes paid. Idempotency-Key; confirming twice answers `AlreadyApproved` |
| `GET/POST/PUT/DELETE /admin/coupons` | Administrator | 1 | |
| `GET /admin/dashboard/summary`, `/sales?granularity=day\|week\|month`, `/sales-by-category`, `/top-products?limit=`, `/abandoned-carts?page=&size=` | Administrator | 1 | Dates are Guatemala days (`from`, `to`; default: the last 30 days). By `PaidAt`, net of returns; 30 requests per minute |
| `GET /admin/audit-log?module=&page=` | Administrator | 1 | |
| `GET/PATCH /admin/users` | Administrator | 1 | Activate or deactivate |
| `GET/POST /admin/bank-accounts`, `PUT /admin/bank-accounts/{id}` | Administrator | 1 | The seed provides them |
| `GET /admin/refunds?status=Pending`, `PATCH /admin/refunds/{id}` | Administrator | 1 | Orphan payments and returns to refund |
| `GET /admin/system/version` | Administrator | 1 | App, schema and procedure versions |
| `GET /admin/system/reconciliation` | Administrator | 1 | Current money and inventory discrepancies; empty when everything adds up |
| `GET /health/live`, `/health/ready` | Public | 1 | `ready` checks the database and schema version |

## Session cookie

`POST /auth/login` and `POST /auth/refresh` set the refresh token in the `refreshToken` cookie: `HttpOnly`, `SameSite=Strict`, `Path=/api/v1/auth`, `Max-Age` equal to `REFRESH_TOKEN_DAYS`, and `Secure` when `APP_PUBLIC_URL` is https. The body keeps returning the same field. `POST /auth/refresh` and `POST /auth/logout` use the `refreshToken` field of the body when it is present and the cookie otherwise (an explicit token wins over the ambient cookie), so Postman and any client that is not a browser keep working. A `401` on renewal clears the cookie, and `logout` always clears it (a logout without a token answers `204`). See [ADR-0026](../adr/0026-refresh-token-in-an-httponly-cookie.md).
