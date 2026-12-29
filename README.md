# .NET Core Web API Template for Front End Department / Back End Course

Starter ASP.NET Core Web API for full-stack internship exercises. It currently implements user registration (email + password, optional email confirmation by code or magic link) and authentication (login with optional email confirmation, JWT access/refresh tokens in HttpOnly cookies, refresh, logout) on PostgreSQL; further exercises add RBAC and more.

## Repository layout

```text
src/FEDept.BackendCourse.GroupA1.Api.Template/    API project
tests/FEDept.BackendCourse.GroupA1.Api.Template.Tests/  Integration tests
```

## Prerequisites

- .NET 10 SDK
- Docker (PostgreSQL and Mailpit for local runs; the tests start PostgreSQL via Testcontainers)

The repository pins its SDK feature band in [`global.json`](global.json). Install SDK `10.0.402` or a later `10.0.x` feature band.

Verify the installed SDK:

```bash
dotnet --version
```

## Run locally

Start PostgreSQL and [Mailpit](https://mailpit.axllent.org/) (local SMTP catcher), apply the migrations, then run the API:

```bash
docker compose up -d
dotnet tool restore
dotnet ef database update --project src/FEDept.BackendCourse.GroupA1.Api.Template
dotnet run --project src/FEDept.BackendCourse.GroupA1.Api.Template
```

Emails sent by the API are visible at `http://localhost:8025`. The schema is managed by EF Core migrations only (`src/.../Data/Migrations`); the API never creates or alters tables on startup. To add a migration after changing the model:

```bash
dotnet ef migrations add <Name> --project src/FEDept.BackendCourse.GroupA1.Api.Template --output-dir Data/Migrations
```

By default, the development profiles expose the API at:

- HTTP: `http://localhost:5117`
- HTTPS: `https://localhost:7135`

To run a specific profile:

```bash
dotnet run --project src/FEDept.BackendCourse.GroupA1.Api.Template --launch-profile https
```

If the HTTPS development certificate is not trusted, run:

```bash
dotnet dev-certs https --trust
```

## Endpoints

| Method | Route | Purpose |
| --- | --- | --- |
| `GET` | `/health` | Confirms that the API is running. Returns `200 OK`. |
| `POST` | `/auth/register` | Registers a guest by `email` + `password`. `201` with the active user, or `202` when email confirmation is required. |
| `POST` | `/auth/register/confirm` | Confirms with `attemptId` + `code` (OTP) or `token` (magic link). `200` with the active user. |
| `POST` | `/auth/register/resend` | Sends a new code/link for a pending `email`, at most once per 60 seconds. `202`. |
| `POST` | `/auth/login` | Signs in by `email` + `password`. `204` + auth cookies, or `202` with `attemptId` when login confirmation is on. |
| `POST` | `/auth/login/confirm` | Finishes sign-in with `attemptId` + `code` (OTP) or `token` (magic link). `204` + auth cookies. |
| `POST` | `/auth/login/resend` | Sends a new code/link for `attemptId`, at most once per 60 seconds. `202`. |
| `POST` | `/auth/refresh` | New token pair from the `refresh_token` cookie. `204` + auth cookies. |
| `POST` | `/auth/logout` | Clears both auth cookies. Always `204`. |
| `GET` | `/auth/me` | Example protected endpoint: `200` with `userId` for a valid access cookie, otherwise `401`. |
| `GET` | `/health/ready` | Readiness: `200` when the current RBAC policy is loaded, otherwise `503`. |
| `GET` `POST` `PUT` `DELETE` | `/admin/rbac/...` | RBAC administration (roles, permissions, grants, user roles); requires `rbac@manage`. See [RBAC](#rbac). |
| `GET` | `/users/{userId}` | Safe profile of a user; `users@read`, plus `users@read_any` for another user. See [User profile](#user-profile). |
| `GET` | `/users/{userId}/photo` | Profile photo (`image/webp`) with the same access rules. |
| `PATCH` | `/users/{userId}` | Change `displayName`; `email` and `status` need `users@update_any`. See [Profile changes](#profile-changes). |
| `PUT` `DELETE` | `/users/{userId}/photo` | Upload (multipart `file`) or clear the profile photo. |
| `POST` | `/users/{userId}/email-change` (+ `/resend`, `/confirm`) | Self-service email change confirmed by OTP or magic link. |

## Registration

Configuration (`Registration` section; environment variables use `__`, e.g. `Registration__ConfirmationEnabled=true`):

| Key | Meaning |
| --- | --- |
| `ConfirmationEnabled` | Scenario flag "registration": new users must confirm their email. Affects new registrations only; already issued attempts stay confirmable. Development: `true`. |
| `ConfirmationMethod` | `Otp` (6-digit code) or `MagicLink`. Chosen by the server only. |
| `HmacKey` | Base64 key, at least 32 bytes, for HMAC-SHA256 of codes/tokens. Required; a dev-only key is in `appsettings.Development.json`, other environments must supply their own (`openssl rand -base64 32`). |
| `MagicLinkUrl` | Frontend page that receives `?token=...` and POSTs it to `/auth/register/confirm` (opening the link never activates the account). |
| `RegisterRateLimit`, `ResendRateLimit` | Per-client-IP fixed window: `PermitLimit` requests per `WindowSeconds`. |

SMTP settings live in the `Smtp` section (defaults point to Mailpit on `localhost:1025`).

Behavior summary:

- Email is trimmed and lower-cased; `user+tag@example.com` is a separate address. Uniqueness is enforced by the `ux_users_email` index; a pending account already occupies its email.
- Password: 8–128 characters, at least one letter (any alphabet) and one digit; surrounding whitespace is kept. Stored as an Argon2id hash (m=19 MiB, t=2, p=1) with its own salt.
- OTP: 6 digits, 10 minutes, 5 wrong entries consume the attempt (the 5th entry can still succeed; afterwards `429`). Magic link: 32 random bytes, single use, 10 minutes. Only HMAC-SHA256 of the secret is stored and compared in constant time.
- Resend re-issues the same attempt (same `attemptId`, same method): new secret, TTL restarted, attempts reset.
- If SMTP rejects the email the pending user and attempt are kept and the API returns `503`; use resend (after the 60-second cooldown).
- Errors are RFC 9457 problem details with a machine-readable `code`: `validation_failed` (400), `invalid_confirmation` (400), `email_taken` (409), `attempts_exhausted` / `resend_too_early` / `rate_limited` / `contended` (429, with `Retry-After`), `email_delivery_failed` (503).
- No session or tokens are issued by registration. RBAC is not connected yet, so no `user` role is assigned; the code marks where it will go (same transaction as activation).
- Audit log events (IDs 1000–1030) cover registrations, email sends, confirmations and resends; passwords, hashes, codes, tokens and request bodies are never logged.

## Authentication

Settings are flat keys, so the environment variables have exactly these names (e.g. `JWT_ISSUER=https://api.example.com`). Keys are base64 of at least 32 random bytes (`openssl rand -base64 32`), and all four keys must be different. If a key is missing, malformed, short or reused, the application stops at startup and the error names the setting (never its value). `appsettings.Development.json` contains dev-only keys; every other environment must supply its own.

| Key | Meaning |
| --- | --- |
| `JWT_ACCESS_SECRET`, `JWT_REFRESH_SECRET` | HS256 signing keys for access (15 min) and refresh (30 days) tokens. Required, different. |
| `JWT_ISSUER`, `JWT_AUDIENCE` | `iss` / `aud` used when issuing and validating. Required. |
| `LOGIN_CHALLENGE_HMAC_KEY` | HMAC-SHA256 key for login codes and magic link secrets. Required. |
| `AUDIT_LOG_HMAC_KEY` | HMAC key for pseudonymous audit IDs of unknown emails (no address in logs). Required. |
| `LOGIN_EMAIL_CONFIRMATION_ENABLED` | `true`: a correct password is followed by an email challenge. Read per request: a change affects new logins only. Development: `true`. |
| `LOGIN_EMAIL_CONFIRMATION_METHOD` | `otp` or `magic_link`. An existing attempt keeps its own method. |
| `LOGIN_MAGIC_LINK_URL` | Frontend page; the email links to `<url>#token=<attemptId>.<secret>`. The page reads the fragment and POSTs it to `/auth/login/confirm`. |
| `FRONTEND_ORIGIN` | Exact trusted frontend origin when it differs from the API's origin. Empty (default): same origin, no CORS. |
| `FRONTEND_CROSS_SITE` | `true` when that origin is on another site: auth cookies get `SameSite=None; Secure`. |

Behavior summary:

- Cookies: `access_token` (`Path=/; Max-Age=900`) and `refresh_token` (`Path=/auth/refresh; Max-Age=2592000`), both `HttpOnly; Secure; SameSite=Strict`, host-only. Tokens never appear in a body, a JS-readable header or a URL.
- JWT payload is exactly `sub, iss, aud, iat, exp, token_use`, with HS256 only and 30 seconds of clock skew. No sessions are stored: refresh rotates the pair but does not revoke the used refresh token, and logout only clears this client's cookies.
- Every token (access check, refresh) and every login is accepted only for an existing user whose `status` is `active` (`pending`, `blocked`, `deleting`, `deleted` are refused). Roles are never read from the token; the access check passes only the `userId` on.
- Login errors are neutral: unknown email, wrong password and non-active status give the same `401 invalid_credentials` (an unknown email is checked against a dummy hash, so timing matches). Session errors are `401 invalid_session`. If the database is down the API returns `503 service_unavailable`, not `401`.
- Email challenge: OTP is 6 digits with 5 entries (the 5th is still checked, then `429 attempts_exhausted`); magic link is 32 random bytes with no entry counter. Both last 10 minutes from the last send. Resend and a repeated login are allowed once per 60 seconds; both replace the secret. Each user has at most one open attempt (partial unique index). Login, confirm and resend lock the user row and then the attempt row (`FOR UPDATE`). The attempt is committed before SMTP is contacted; if SMTP fails, the `503` still carries `attemptId` so the client can resend.
- Rate limits: `/auth/login` 30 requests/min per IP and 5 failed password checks per email+IP per 15 minutes (checked before hashing; in-memory, per instance). `/auth/refresh` 30 requests/min per IP.
- CSRF: an unsafe request whose `Origin` is not the API's own origin is accepted only from `FRONTEND_ORIGIN` with the `X-CSRF-Protection: 1` header; otherwise `403 csrf_rejected`. Requests without `Origin` (curl, server-to-server) are not affected.
- Error codes: `validation_failed`, `invalid_confirmation` (400); `invalid_credentials`, `invalid_session` (401); `csrf_rejected` (403); `rate_limited`, `resend_too_early`, `attempts_exhausted` (429, with `Retry-After`); `email_delivery_failed`, `token_issue_failed`, `service_unavailable` (503).
- Audit log events: 2000–2050 for authentication and 900–920 for rate limit, database and CSRF. They carry user IDs, attempt IDs, methods and reasons, and JWT failures are reported only as a category (`missing`, `malformed`, `signature`, `expired`, `claims`, `token_use`, `user_inactive`). Emails, passwords, hashes, codes, link tokens, JWTs, cookies and keys are never logged; the request ID comes from the logging scope.

Example requests are available in [`FEDept.BackendCourse.GroupA1.Api.Template.http`](src/FEDept.BackendCourse.GroupA1.Api.Template/FEDept.BackendCourse.GroupA1.Api.Template.http).

## RBAC

Access is granted through roles: a user may have several roles, each role has grants of a permission with all or some of its actions. Missing configuration always means "denied". The schema lives in the tables `roles`, `permissions`, `permission_actions`, `role_grants`, `role_grant_actions`, `user_roles` and `rbac_policy_state` (policy version).

| Key | Meaning |
| --- | --- |
| `RBAC_BOOTSTRAP_ADMIN_USER_ID` | ID of an existing user who gets the `admin` role from the initial configuration. Optional; a value that is not a user ID stops the application at startup. |

Initial configuration runs at startup, once, and only while RBAC has no roles and no permissions:

- permissions `rbac` (`manage`) and `users` (`read`, `read_any`, `update`, `update_any`, `delete`, `delete_any`, `list`);
- role `user`: `users@read`, `users@update`, `users@delete`; role `admin`: `rbac@manage` and every `users` action, including ones added later;
- `admin` goes to `RBAC_BOOTSTRAP_ADMIN_USER_ID`, `user` to every other existing user except `pending` ones; the policy version becomes `1`.

If the setting is empty or the user does not exist, nothing is created and RBAC stays empty (a warning/error is logged). On a fresh database: register the first user, set `RBAC_BOOTSTRAP_ADMIN_USER_ID` to their ID and restart. Later restarts change nothing. Several instances starting at once are serialized by a row lock on `rbac_policy_state`.

Default role: when registration makes a user `active` (directly, or by OTP / magic link confirmation), the `user` role is assigned in the same transaction unless the user already has it. `pending` users get no role. Before the bootstrap there is no `user` role, so nothing is assigned (event 3030) and the bootstrap assigns it later. This does not change the policy version: user role assignments are read on every access check, not cached in the snapshot.

Access check (`AccessControl.AuthorizeAsync(userId, permission, action)` → `Allowed`, `Denied` or `Unavailable`):

- Each instance keeps an immutable snapshot of permissions, actions and role grants, loaded at startup. User role assignments are not cached: every check reads the policy version and the user's roles in one query.
- If the version differs from the snapshot, a new snapshot is read in one consistent transaction, validated (grants reference existing roles, permissions and actions; an all-actions grant has no explicit actions) and only then swapped in. Concurrent requests trigger one reload.
- Access is allowed when at least one role has a grant of the permission covering the action (an all-actions grant covers every current action). Anything unknown or not normalized is denied. Roles in the JWT are never used.
- If the database or a valid snapshot is unavailable, the result is `Unavailable` (503); an older snapshot is never used instead. A committed change that fails to load keeps returning `Unavailable` until a reload succeeds.
- `GET /health/ready` returns `200` only when the snapshot of the current version is loaded, otherwise `503` with no details. `GET /health` stays a liveness check.
- Audit log events: 3000–3004 (bootstrap), 3010–3013 (snapshot loaded, rejected, load failed, check unavailable), 3020–3022 (access denied with user, permission, action and operation; check unavailable; endpoint without a permission).

Protecting endpoints. Every endpoint states its access explicitly:

| Marker | Meaning |
| --- | --- |
| `.RequirePermission("users", "read")` | Session (`401 invalid_session` otherwise), then RBAC: `403 forbidden` or `503 service_unavailable` before the handler runs. Names are fixed on the server and validated at startup. |
| `.AllowAnonymous()` | Public: health checks, OpenAPI, registration and login. |
| `.RequireAuthorization()` | Session only, no RBAC: reserved for the authentication module (`/auth/me`). |
| nothing | Denied by default: `401` without a session, `403` with one (logged as a configuration error). |

The `403` body is the same for every request (no roles, permissions or hints whether the target exists), so a protected handler can look up its resource only after access is granted. Unknown routes and methods still get `404`/`405` from routing.

### RBAC administration API

Every operation requires `rbac@manage` (`403` before any validation or lookup, so `404` is only seen by administrators). Every change runs in one transaction that locks `rbac_policy_state`, applies the change, checks that at least one **active** user still has `rbac@manage`, increments the policy version and commits; a rejected change leaves data and version untouched. The next request (on any instance) uses the new version without a restart or a new token.

| Method | Route | Body / result |
| --- | --- | --- |
| `GET` | `/admin/rbac/roles` | `200` roles by name |
| `POST` | `/admin/rbac/roles` | `{ name, description? }` → `201` role |
| `PUT` | `/admin/rbac/roles/{roleId}` | `{ name, description? }` → `200` role |
| `DELETE` | `/admin/rbac/roles/{roleId}` | `204`; `409 role_in_use` if it has grants or users |
| `GET` | `/admin/rbac/permissions` | `200` permissions with `actions` |
| `POST` | `/admin/rbac/permissions` | `{ name, description?, actions }` → `201` |
| `PUT` | `/admin/rbac/permissions/{permissionId}` | `{ name, description?, actions }` → `200`; `409 action_in_use` when removing an explicitly granted action |
| `DELETE` | `/admin/rbac/permissions/{permissionId}` | `204`; `409 permission_in_use` if granted to a role |
| `GET` | `/admin/rbac/grants` | `200` grants |
| `POST` | `/admin/rbac/grants` | `{ roleId, permissionId, actions? }` → `201`; missing/empty `actions` = all current and future actions (`allActions: true, actions: []`) |
| `PUT` | `/admin/rbac/grants/{grantId}` | same body → `200` |
| `DELETE` | `/admin/rbac/grants/{grantId}` | `204` |
| `GET` | `/admin/rbac/users/{userId}/roles` | `200 { userId, roleIds }` |
| `PUT` | `/admin/rbac/users/{userId}/roles` | `{ roleIds }` → `200 { userId, roleIds }`; `[]` removes every role |

Rules: names (roles, permissions, actions) are trimmed and lower-cased, then must match `^[a-z][a-z0-9._-]{0,63}$`; `description` is trimmed, at most 500 characters, empty is stored as `null`; a permission has 1–64 unique actions; ids are server-generated UUIDs.

Errors: `400 validation_failed` (with `errors` per field: malformed id, name, description, repeated value, action not in the permission); `404 not_found`; `409` `role_name_taken`, `permission_name_taken`, `grant_exists`, `role_in_use`, `permission_in_use`, `action_in_use`, `last_rbac_manager`; `503 service_unavailable`. Audit events: 3040 (change: actor, operation, entity, new version) and 3041 (rejected: actor, operation, entity, version, status, code). Descriptions and request bodies are never logged.

## User profile

| Key | Meaning |
| --- | --- |
| `PUBLIC_API_BASE_URL` | Absolute `https` address of this API without query or fragment, e.g. `https://api.example.com`. `photoUrl` is built from it. Required. |
| `PHOTO_STORAGE` | `s3` (production) or `local` (Development only, one instance). |
| `PHOTO_STORAGE_LOCAL_PATH` | Folder for `local`, relative to the content root (`App_Data/photos` in Development). |
| `PHOTO_S3_BUCKET`, `PHOTO_S3_REGION` | Bucket and AWS region. |
| `PHOTO_S3_SERVICE_URL`, `PHOTO_S3_FORCE_PATH_STYLE` | For S3-compatible servers other than AWS. |
| `PHOTO_S3_ACCESS_KEY`, `PHOTO_S3_SECRET_KEY` | Optional, set together; otherwise the default AWS credential chain is used. |

Invalid settings stop the application at startup; messages name the key, never the value.

The users table stores `display_name` (1–80 code points, NFC, no control characters; validated by `UserDisplayName` on write) and `photo_key` (an opaque storage key that never leaves the API).

Order of checks for both operations: session (`401`) → `users@read` (`403`) → `userId` format (`400`: 1–128 of `A-Z a-z 0-9 _ -`) → for another user's id `users@read_any` (`403`) → lookup (`404`). Both `403`s happen before the target is looked up, so they look the same for existing and missing users. `userId` is compared with the caller's id as given: the same id in another case counts as another user.

`GET /users/{userId}` → `200`:

```json
{ "id": "…", "email": "ann@example.com", "displayName": "Ann", "photoUrl": "https://api.example.com/users/…/photo",
  "status": "active", "createdAt": "2026-12-21T10:00:00+00:00", "updatedAt": "2026-12-21T10:00:00+00:00" }
```

Exactly these seven fields. `displayName` is `null` when not set; `photoUrl` is `null` without a photo and for `deleting`/`deleted` users. A target with any of the five statuses is visible to a caller with the needed permissions.

`GET /users/{userId}/photo` → `200` with the WebP bytes (streamed), `Content-Type: image/webp`, `X-Content-Type-Options: nosniff`, `Cache-Control: private, max-age=300`. `404` without touching the storage when the user or photo is missing or the user is `deleting`/`deleted`. `503` when the storage is unavailable or the stored key has no object (logged as an inconsistency).

Rate limit per user, shared by both operations: 120 requests a minute for own data, 60 for other users → `429 rate_limited`.

Audit events: 5000 (foreign reads and every `404` after access: operation, `self`/`foreign`, actor, target, result, duration, request id), 5001 (`users@read_any` denied: operation path and permission, no target), 5002 (RBAC or storage unavailable), 5003 (photo key without object), 4000 (storage error type), 900 (rate limit: policy and user). Emails, names, photo URLs and bytes, storage keys and secrets are never logged.

## Profile changes

| Key | Meaning |
| --- | --- |
| `EMAIL_CHANGE_METHOD` | `otp` (default) or `magic_link`; chosen by the server, never by the client. |
| `EMAIL_CHANGE_HMAC_KEY` | Base64 of at least 32 random bytes, different from every other key. Without a usable key `/health/ready` is `503` and email change answers `503`. |
| `EMAIL_CHANGE_MAGIC_LINK_URL` | Frontend page that reads `#token=…` and POSTs it to `/users/{userId}/email-change/confirm` with the session cookie. |
| `STORAGE_CLEANUP_ENABLED`, `STORAGE_CLEANUP_INTERVAL_SECONDS` | Background deletion of old photo objects (default on, every 15 s). |

Every operation: session (`401`) → CSRF for cross-origin requests (`403 csrf_rejected`) → `users@update` (`403`) → for another user's id `users@update_any` (`403`) → lookup (`404`). Targets in `pending`, `deleting` or `deleted` get `409 user_state`. Success returns the safe profile (seven fields).

`PATCH /users/{userId}` — JSON object with 1–3 of `displayName` (string or `null` to clear), `email`, `status` (`active` / `blocked`). Unknown, repeated or read-only fields, an empty object and `null` email/status are `400`. `email` and `status` need `users@update_any` even for one's own id. Values equal to the current ones are a no-op (`200`, `updatedAt` unchanged). A taken email is `409 email_taken`; of two concurrent requests for one address the unique index lets exactly one win. A direct email change closes the target's open email change as `admin_override`. Blocking closes the user's open login and email change challenges (`user_inactive`); the next access or refresh is `401`. Blocking the last active user with `rbac@manage` is `409 last_rbac_manager` (serialized with RBAC changes by the same lock).

Email change (own account only, otherwise `403`):

| Step | Body | Result |
| --- | --- | --- |
| `POST …/email-change` | `{ newEmail }` | `202 { confirmationRequired, method, challengeId, expiresInSeconds: 600, resendAfterSeconds: 60 }`; the code or link goes to the new address only. Current address or taken one: `409`. |
| `POST …/email-change/resend` | `{ challengeId }` | `202`, new secret, the old one stops working. |
| `POST …/email-change/confirm` | `{ challengeId, code }` or `{ token }` | `200` profile with the new email. |

A new email or resend within 60 seconds is `429 resend_too_early`; more than five emails an hour is `429 rate_limited`. If SMTP refuses after the commit: `503 email_delivery_failed` with `challengeId`, `method`, `retryAfterSeconds` — continue with resend. The fifth wrong code is `400 attempts_exhausted`, later calls `429`; a wrong link does not count. Expired (10 minutes after the last send), replaced, confirmed or `user_inactive` challenges are `400 invalid_confirmation`; `admin_override` and `email_conflict` are `409`. If another account took the address meanwhile, only the email update is rolled back (savepoint), the challenge is closed as `email_conflict` and the answer is `409`.

Photo: `PUT /users/{userId}/photo` takes `multipart/form-data` with exactly one part, a file named `file` (JPEG, PNG or WebP, at most 5 MiB; reading stops after the limit → `413`). Type mismatch or another format → `415`; damaged, animated, smaller than 64 or larger than 4096 px per side → `400`. The image is turned by its EXIF orientation, shrunk to fit 1024×1024, stripped of metadata and stored as WebP under a random key. `DELETE /users/{userId}/photo` → `204` (also when there is no photo).

Partial failures: the new object is written before the database changes and is guarded by an `upload_unconfirmed` job, so an object that never got linked is deleted after an hour. Replacing or clearing a photo creates a `storage_cleanup_jobs` row in the same transaction; the worker deletes the object (`not_found` counts as done, a key still used by a user is never deleted), retrying an unavailable storage every minute up to five attempts before `failed`.

Rate limits per user: 30 changes an hour for PATCH and photo operations.

Audit events: 5100–5103 (PATCH result with field names, status changes, email conflicts), 5200–5203 (email change: created, resent, sent, confirmed, rejected with reason), 5300–5301 (photo uploaded, cleared, rejected), 5400–5404 (cleanup queued, done, retry, failed). Values, addresses, names, file contents, keys and secrets are never logged.

## OpenAPI

OpenAPI is enabled in the Development environment. After starting the API, the document is available at:

```text
http://localhost:5117/openapi/v1.json
```

The template currently exposes the OpenAPI document only; it does not include a Swagger or Scalar user interface.

## Frontend integration

The simplest setup is one origin: serve the frontend and the API from the same host, or proxy `/auth` and the API routes through the frontend dev server (for example Vite's `server.proxy`). Then no CORS or CSRF header is needed and the cookies stay `SameSite=Strict`.

For a frontend on another origin, set `FRONTEND_ORIGIN` (and `FRONTEND_CROSS_SITE=true` if it is on another site, for example another domain or `http` vs `https`). The browser must send `credentials: "include"` and the header `X-CSRF-Protection: 1` on every POST. The JavaScript never sees the tokens: on `401 invalid_session` call `POST /auth/refresh` once, then retry, or go to the login form.

## Build

```bash
dotnet build FEDept.BackendCourse.GroupA1.Api.Template.sln
```

## Test

```bash
dotnet test FEDept.BackendCourse.GroupA1.Api.Template.sln
```

The test project uses xUnit. Registration and authentication tests are integration tests against a real PostgreSQL started by [Testcontainers](https://dotnet.testcontainers.org/) (Docker must be running) with the real migrations applied; email delivery and time are faked.

## Repository conventions

- `.editorconfig` defines shared whitespace and C# style settings.
- `.gitignore` excludes build products, IDE-specific files, test output, and local-only configuration.
- Do not commit secrets. Use environment variables or .NET User Secrets for development credentials; `appsettings.Local.json` is ignored for non-secret local overrides.
