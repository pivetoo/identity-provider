# Identity Provider: Design

- **Status:** approved
- **Date:** 2026-12-31. Revised on 2027-01-01: separate Api and Worker, e-mail delivery, password recovery

## 1. Intent

An OpenID Connect provider for .NET that serves several tenants from one deployment. Each tenant has its own users, applications, signing keys and issuer URL. Applications send people here to sign in and receive tokens that any standard library can validate.

This is a portfolio project. It has to demonstrate **security under attack**: every defense it claims is backed by a test that performs the attack.

### Goals

- Anyone can run the provider and a sample application with one command, and sign in within minutes.
- Every row of the attack table in section 12 is an automated test against the real HTTP server and a real database.
- The OpenID Foundation conformance suite runs in CI, and its result is published, failures included.
- The design is small enough to be explained in an interview.

### Non-goals (v1)

Sign-up, multi-factor authentication, passkeys, social login, consent screens, an admin UI, organizations inside a tenant, dynamic client registration, SAML, Redis, Kubernetes, message brokers, microservices.

Browser-only and native applications are also out. The first need cross-origin access to the token endpoint, and the second need redirect addresses with variable ports. v1 serves web applications that have a server.

Section 17 lists what may come later.

### Anti-goals

- Looking production-certified. The README states that this is a study project and must not protect real accounts.
- Using the word "certified". The project reports how many conformance modules pass.
- Writing cryptography. The protocol is hand-written; signing, hashing and encryption come from established libraries.
- Publishing performance numbers that were not measured.

## 2. Approaches considered

### Protocol

| Approach | Trade-off | Outcome |
|---|---|---|
| OpenIddict | Mature, and the right choice for a real .NET product. Here, most attack tests would be testing OpenIddict | Rejected |
| Keycloak or another ready-made server | Nothing to build, so nothing to demonstrate | Rejected |
| **Hand-written protocol on ASP.NET Core** | More work and more ways to be wrong, which is why the attack tests and the conformance suite exist | **Chosen** |

The README answers the obvious question directly: for a real product, use an established provider.

### Tenancy

| Approach | Trade-off | Outcome |
|---|---|---|
| Organizations only: one account per person, who picks a company at sign-in | Convenient in B2B products, but two products on the same server would share users and keys | Rejected as the base |
| **Isolated tenants, each with its own users, keys and issuer** | A person in two tenants has two accounts. In return, a token from one tenant fails signature validation in another | **Chosen** |

The two are layers, not alternatives. A tenant is a product that uses this server; organizations are that product's customers. v1 builds the isolated base, and organizations inside a tenant are the first step after it.

### Processes

| Approach | Trade-off | Outcome |
|---|---|---|
| One process for everything | Simplest to run, but the code that faces the internet can also manage users, rotate keys and read every table | Rejected |
| **`Server`, `Api` and `Worker`, sharing one database** | More containers. In return, each process has its own database role and secrets, and a slow mail server cannot delay a sign-in | **Chosen** |
| Independent services, each with its own data | Distributed transactions around users and tokens, with no benefit at this size | Rejected |

The queue for background work is a PostgreSQL table. The volume does not justify a message broker.

### Data isolation

| Approach | Trade-off | Outcome |
|---|---|---|
| Filter by tenant in application code only | One forgotten filter leaks data | Rejected |
| One database per tenant | Strongest separation, but every migration and connection is multiplied | Rejected |
| **One database with row-level security** | Every access needs a transaction that names its tenant. A forgotten filter returns nothing instead of leaking | **Chosen** |

## 3. Technology

| Concern | Choice |
|---|---|
| Runtime | .NET 10, ASP.NET Core Minimal APIs, Razor Pages for the sign-in pages |
| Database | PostgreSQL, EF Core, migrations |
| Tokens | `Microsoft.IdentityModel.JsonWebTokens`, RS256 |
| Password hashing | Argon2id, with OWASP's minimum: 19 MiB of memory, 2 iterations, 1 thread |
| E-mail | SMTP through MailKit; Mailpit in Compose, so messages can be read locally |
| Management API errors | Problem Details (RFC 9457) |
| Tests | xUnit, Testcontainers, OpenID conformance suite |
| Delivery | Docker Compose, GitHub Actions |

**Conventions**

- All code, commits, database objects, logs, pages and documentation are in English.
- Database objects use `snake_case`; C# follows standard .NET naming.
- Identifiers are UUID v7. Timestamps are UTC, stored as `timestamptz`.
- Codes, refresh tokens and session identifiers are 256 random bits, and only their SHA-256 hash is stored.

### Standards

| Standard | Used for |
|---|---|
| [OpenID Connect Core](https://openid.net/specs/openid-connect-core-1_0.html), [Discovery](https://openid.net/specs/openid-connect-discovery-1_0.html), [RP-Initiated Logout](https://openid.net/specs/openid-connect-rpinitiated-1_0.html) | Sign-in, metadata, sign-out |
| [RFC 6749](https://www.rfc-editor.org/rfc/rfc6749.html), [RFC 7636](https://www.rfc-editor.org/rfc/rfc7636.html), [RFC 7009](https://www.rfc-editor.org/rfc/rfc7009.html) | OAuth 2.0, PKCE, token revocation |
| [RFC 9700](https://www.rfc-editor.org/rfc/rfc9700.html) | Current security practice for OAuth 2.0 |
| [RFC 9068](https://www.rfc-editor.org/rfc/rfc9068.html), [RFC 9207](https://www.rfc-editor.org/rfc/rfc9207.html) | JWT access tokens, issuer in the authorization response |

[OAuth 2.1](https://datatracker.ietf.org/doc/draft-ietf-oauth-v2-1/) is still a draft, so the project does not claim to implement it.

## 4. Architecture

```text
 Browser ─────> Server ───┐
    │        /t/acme      │
    │        /t/globex    ├──> PostgreSQL <──── Worker ──SMTP──> mail server
    v                     │   (row-level        keys, e-mail,
 Sample app               │    security)        cleanup
                          │
 Integration ─> Api ──────┘
 (later, the admin panel)
```

| Project | Responsibility |
|---|---|
| `IdentityProvider.Server` | Sign-in pages and the OpenID Connect endpoints |
| `IdentityProvider.Api` | Management of users |
| `IdentityProvider.Worker` | E-mail delivery, key rotation, deletion of expired rows, command line |
| `IdentityProvider.Domain` | Validation and state rules. No infrastructure dependencies |
| `IdentityProvider.Infrastructure` | EF Core, tenant isolation, key storage, password hashing, mail |
| `SampleApp` | A web application that signs in with Microsoft's OpenID Connect handler |

```text
src/                       the six projects above
tests/
  IdentityProvider.UnitTests/
  IdentityProvider.IntegrationTests/
conformance/               suite configuration and expected results
docs/
docker-compose.yml
```

The three processes share the code and the database, and are released together. If the `Worker` stops, people keep signing in and e-mails wait in the queue. Key rotation and deletion hold a PostgreSQL advisory lock, so that only one `Worker` does them.

The `Worker` executable also has a command line: `migrate`, `seed`, `keys rotate --tenant <slug> [--compromised]` and `mail test --tenant <slug> --to <address>`.

`docker compose up` starts the provider with two tenants, `acme` and `globex`, one user and one sample application in each. The issuer is compared exactly, so the browser and the sample containers must reach the provider at the same URL.

## 5. Invariants

These rules drive every design choice and every test.

1. **The tenant comes from the URL path only.** Never from a header, a body, or a token that has not been validated.
2. **No tenant, no rows.** Outside a transaction that names its tenant, tenant tables look empty.
3. **Nothing redirects to an unverified address.** Until the client and its `redirect_uri` are validated, errors stay on the provider's own page.
4. **A code is exchanged once. A refresh token is used once.** This includes concurrent requests.
5. **Reuse is treated as theft.** Reusing a code or a refresh token revokes its grant: everything that application received from that authorization.
6. **Ending access ends it everywhere the provider decides.** Sign-out, deactivation and a password change stop refresh and userinfo immediately.
7. **Secrets are never stored in plain text.** Private keys are encrypted; tokens, codes and client secrets are hashed; passwords use Argon2id.
8. **Every endpoint is closed unless listed as public.**
9. **Failure means no access.** If a check cannot be completed, the request is denied.
10. **Each process can only do its own job.** Its database role and its secrets do not allow more.

## 6. Tenants and isolation

- The issuer is `https://{host}/t/{slug}`. Discovery is at `{issuer}/.well-known/openid-configuration`. An unknown slug returns `404`.
- Every tenant table has a `tenant_id`, row-level security enabled and forced, and a policy comparing it with the transaction's tenant. The setting is local to the transaction, so a pooled connection cannot carry it to another request.
- Each process connects with its own role. None owns the tables or can bypass row-level security. Migrations and seeding use the owner, which no running process has.

| Role | Can | Cannot |
|---|---|---|
| `Server` | Sign people in, issue and revoke tokens, queue e-mails, change a password through a reset link | Create users or clients, write signing keys |
| `Api` | Manage users, revoke their sessions and grants, read public keys | Read private keys, password hashes, tokens or the e-mail queue |
| `Worker` | Create and rotate keys, send e-mails, create reset links, delete expired rows, revoke grants when a key is compromised | Read password hashes, create users or clients |

- Foreign keys between tenant tables include `tenant_id`, so a row cannot reference another tenant's row.
- Two tables have no policy, and the catalog test in section 12 names them as the only exceptions. `tenants` holds the id, the slug and the name; every process can only read it, and the `Worker` uses it to visit one tenant at a time. `server_keys` holds the encrypted keys that protect forms and sign-in requests for the whole server; each protected value is bound to its tenant, so it is useless in another.
- Session cookies are named per tenant, and the lookup runs inside the tenant, so a session from `acme` does not exist in `globex`.

**Known limitation:** tenants share one web origin. A script injection in the provider's pages would affect all of them. Separate hostnames per tenant would fix this and are left for later.

## 7. Sign-in

### Clients

| Type | Authentication | PKCE |
|---|---|---|
| Public | None | Always required; the database rejects a public client without it. Exists in v1 to prove this rule |
| Confidential | `client_secret_basic` or `client_secret_post` | Required by default, can be turned off per client |

Turning PKCE off exists for one reason: apart from its PKCE module, the conformance suite sends requests without it. No client in the sample data does this. RFC 9700 requires PKCE for public clients and recommends it for confidential ones.

Client secrets have at least 32 characters and are meant to be generated. That is why a SHA-256 hash is enough for them, unlike passwords. Seeding rejects shorter ones.

### Flow

1. The application sends the browser to `/connect/authorize`.
2. The provider validates the client, then the exact `redirect_uri`, then everything else, in that order.
3. Without a usable session, the browser goes to the sign-in page. The validated request travels in the URL, encrypted and valid for 10 minutes. It is not stored, so anonymous requests cannot fill the database.
4. After sign-in, the provider validates the request again from the beginning.
5. In one transaction, it creates a grant and a code, then redirects with `code`, `state` and `iss`.
6. The application exchanges the code at `/connect/token`.

`GET` and `POST` are both accepted. A `POST` is redirected to a `GET`, because the browser does not send a `SameSite=Lax` cookie on a cross-site `POST`.

### Request parameters

| Parameter | Behavior |
|---|---|
| `response_type` | Only `code` |
| `response_mode` | Only `query`, which is the default for `code`. The .NET handler asks for `form_post` unless told otherwise, so the README shows this setting |
| `scope` | Must include `openid`. Unknown scopes and scopes the client is not allowed are ignored, and the token response lists what was granted |
| `state`, `nonce` | Optional; returned unchanged |
| `code_challenge_method` | Only `S256` |
| `prompt=none` | Never shows a page; returns `login_required` when a sign-in would be needed |
| `prompt=login`, `max_age` | Force a new sign-in; `auth_time` is the time of the real sign-in |
| `prompt=select_account` | Shows the sign-in page, where another account can be used |
| `prompt=consent` | Accepted without showing a page. Applications are approved by the tenant's operator when they are registered |
| `id_token_hint` | If it names a different user than the session, a new sign-in is required |
| `login_hint` | Fills in the e-mail field |
| `request`, `request_uri` | Return `request_not_supported` and `request_uri_not_supported` |
| Anything else | Ignored |

### Sessions

- A session lasts 12 hours, without sliding renewal.
- The cookie is `Secure`, `HttpOnly`, `SameSite=Lax`, host-only, and holds only the random identifier.
- Every successful sign-in changes the identifier in the cookie, so an identifier planted earlier is worthless.
- When the **same user** signs in again, the session continues: its sign-in time is updated and its 12 hours restart. Grants of other applications are not affected, and each keeps its own sign-in time.
- When a **different user** signs in, the previous session is revoked with its grants.

### Pages

Sign-in, forgotten password, new password, sign-out confirmation, signed out and error. They work without JavaScript, use antiforgery tokens, cannot be framed and have a strict content security policy. That policy must allow the form to end at the client's validated redirect origin, because browsers apply `form-action` to redirects after a submission.

## 8. Tokens

### Grants

A **grant** is the record of one user's authorization for one client: user, client, session, scopes and sign-in time. The code, the refresh tokens and the user's access tokens all point to it, so revoking the grant ends them together.

Code exchange and refresh lock the grant row first. This makes concurrent attempts run one at a time, with no special case for races.

### Types

| Token | Format | Lifetime |
|---|---|---|
| Authorization code | Opaque | 60 seconds, one use |
| ID token | JWT, RS256 | 10 minutes |
| Access token | JWT, RS256, type `at+jwt` | 10 minutes |
| Refresh token | Opaque | 7 days, one use; the grant ends 30 days after sign-in |

- The ID token carries `sub`, `nonce`, `auth_time` and `sid`. Profile and e-mail claims come only from userinfo, and only for the scopes granted.
- `email_verified` is `false` until the person uses a reset link sent to that address.
- A client can have one API audience and the scopes that belong to it. The access token's `aud` holds the issuer, for userinfo, plus that audience when one of its scopes was granted.
- Machine tokens, from the client credentials grant, have no user, session, grant or refresh token. They cannot be revoked one by one: disabling the client stops them at the management API.
- Token responses carry `Cache-Control: no-store`.

### Code exchange

- The code must match the client, the `redirect_uri` and the PKCE verifier. A mismatch is `invalid_grant` and leaves the code untouched, so a guess cannot cancel someone's sign-in.
- A `code_verifier` for a code that had no challenge is rejected, as RFC 9700 requires.
- A second exchange by the same client revokes the grant.

### Refresh

- A refresh token is issued when the client allows it and `offline_access` was requested.
- Each use returns a new refresh token and consumes the old one. A partial unique index allows one unconsumed token per grant.
- Before issuing, the provider checks that the grant is active and the user and client are enabled.
- Presenting a consumed token revokes the grant and logs a security event.

**Accepted trade-off:** there is no grace period. An application that sends the same refresh token twice at once, or retries after losing a response, loses its grant and must start a new authorization. The person usually notices nothing, because the session at the provider is still valid and no password is asked. A grace period would give a thief a window.

### Ending access

| Event | Effect |
|---|---|
| Sign-out, or a different user signing in | Revokes the session and every grant created in it |
| Reuse of a code or refresh token | Revokes its grant. The session continues |
| Password change, password reset or deactivation | Revokes all sessions and grants of the user |
| Refresh token revoked at `/connect/revocation` | Revokes its grant |
| Access token revoked at `/connect/revocation` | Revokes its grant |

**Known limitation:** an API that validates access tokens by itself accepts them until they expire, up to 10 minutes. On every call, userinfo checks the grant and the management API checks the client.

### Sign-out

An `id_token_hint` is valid when its signature, issuer and client are. An **expired** one is accepted.

| Hint | Browser session | Result |
|---|---|---|
| Valid | The one in the hint | Signs out and returns to the registered `post_logout_redirect_uri` |
| Valid | None | Revokes the session in the hint, if still active, and returns to the application. Nobody is signed in to be asked |
| Valid | Another one | Asks for confirmation, as the standard requires |
| Missing or invalid | Any | Asks for confirmation and does not return to the application |

- Asking prevents another site from signing the user out.
- A `POST` is redirected to a `GET`, for the same reason as in authorization.
- Other applications are not notified. They lose access on their next refresh.

## 9. Signing keys

```text
pending ──24 h──> active ──90 days──> retired ──24 h──> removed from JWKS
(published)       (published, signs)  (published)
```

- Each tenant has its own 2048-bit RSA keys. The first is created with the tenant and starts active.
- A key is published 24 hours before it signs, so APIs that cache keys already know it. JWKS responses may be cached for 1 hour.
- A partial unique index allows only one active key per tenant.
- `keys rotate` starts a rotation early. With `--compromised`, it replaces the key immediately, removes it from JWKS and revokes every grant of the tenant. Machine tokens stop working because their signature no longer validates.
- Private keys are encrypted with AES-256-GCM. The tenant and key id are authenticated with the ciphertext, so an encrypted key copied to another row does not decrypt.
- The master key comes from an environment variable, given only to the `Server`, which signs, and the `Worker`, which creates keys. Outside development, both refuse to start without it, or with the sample value.
- Public keys are kept for 30 days after removal, only to validate `id_token_hint`. Compromised keys are not.

**Known limitation:** v1 cannot rotate the master key.

## 10. E-mail and password recovery

### Delivery

- A process that needs to send an e-mail inserts a row in `emails`, in the same transaction as the change that caused it. The `Worker` claims rows with `FOR UPDATE SKIP LOCKED`, sends them and records the result.
- A failed delivery is tried again after 1, 5, 15 and 60 minutes, then abandoned and logged.
- A message can arrive twice if the `Worker` stops right after sending it. That is harmless here.
- The queue holds the kind of message and the recipient, never a link or a token.

### Recovery

1. The person types an e-mail. The `Server` queues a `password_reset` and always shows the same page. It does not check whether the account exists, so neither the answer nor its timing can reveal it.
2. The `Worker` looks for an active account. If there is none, nothing is sent.
3. Otherwise it creates a token, stores only its hash, cancels any earlier one and sends the link. The token is never written to the database, and a new attempt creates a new token.
4. The link is valid for 30 minutes. Opening it only shows the form, because mail scanners open links. Submitting the form consumes the token.
5. The new password follows the rules in section 13. All sessions and grants of the user are revoked, and a `password_changed` notice is queued.
6. The person signs in again with the new password. The link does not sign anyone in.

The address in the link comes from configuration, never from the request.

## 11. Endpoints

All routes start with `/t/{slug}`, except the health checks: every web process has `GET /health/live` and `GET /health/ready`.

### Server

| Method and route | Purpose | Access |
|---|---|---|
| `GET /.well-known/openid-configuration` | Metadata | Public |
| `GET /.well-known/jwks.json` | Public keys | Public |
| `GET`, `POST /connect/authorize` | Start a sign-in | Public |
| `GET`, `POST /login` | Sign-in page | Public |
| `GET`, `POST /password/forgot` | Ask for a reset link | Public |
| `GET`, `POST /password/reset` | Choose a new password | Reset link |
| `POST /connect/token` | Code, refresh and client credentials grants | Client |
| `GET`, `POST /connect/userinfo` | Claims about the user | Access token |
| `POST /connect/revocation` | Revoke a token | Client |
| `GET`, `POST /connect/logout` | Sign out | Public |

### Api

| Method and route | Purpose | Access |
|---|---|---|
| `GET`, `POST /users` | List and create users | `users:read`, `users:write` |
| `GET /users/{id}` | Get a user | `users:read` |
| `PUT /users/{id}/password` | Set a password | `users:write` |
| `POST /users/{id}/deactivate`, `/activate` | Block and unblock | `users:write` |

- OAuth errors follow RFC 6749: `400`, or `401` for `invalid_client`.
- In v1 the `Api` is for machines. A confidential client with the client credentials grant gets a token whose audience is the address of the `Api` for that tenant. The `Api` validates it with the tenant's public keys and checks on every call that the client is still active. Its scopes are never granted through a user's sign-in.
- The admin panel that comes after v1 will use this same `Api`. Until then, it proves that a tenant's machine credential cannot reach another tenant.
- A user of another tenant returns `404`, exactly like one that does not exist.
- Tenants and clients are created by seeding, not by API.

## 12. Attacks

This table is the core of the project. Each row becomes at least one test, named after the attack, that fails if the defense is removed.

| # | Attack | Expected result | Milestone |
|---|---|---|---|
| **Tenant isolation** | | | |
| 1 | Use an `acme` access token on `globex` userinfo or management API | `401` | 5 |
| 2 | Use an `acme` client's credentials at the `globex` token endpoint | `invalid_client` | 5 |
| 3 | Ask for a `globex` user id with an `acme` token | `404` | 5 |
| 4 | Send an `acme` session cookie to `globex` | Treated as signed out | 2 |
| 5 | Query tenant tables without a tenant, or insert a row that references another tenant | No rows; rejected by the database | 1 |
| 6 | Add a table and forget its policy | A test that inspects the database catalog fails | 1 |
| 27 | Use the database role of one process to do another's job, such as reading private keys with the `Api` role | Permission denied | 1 |
| **Authorization** | | | |
| 7 | Unregistered `redirect_uri`, combined with every other invalid parameter | Error page, never a redirect | 2 |
| 8 | Near matches of a registered URI: extra path, query, port, case, encoded characters | Error page | 2 |
| 9 | Exchange the same code in 50 simultaneous requests | One success at most, and the grant ends revoked | 2 |
| 10 | Exchange a code with another client, another `redirect_uri` or a wrong verifier | `invalid_grant` | 2 |
| 11 | Remove PKCE from the request, or use `plain` | Rejected | 2 |
| 12 | Tamper with the encrypted request on the sign-in page | Error page | 2 |
| 13 | Submit the sign-in form from another site | Rejected | 2 |
| 14 | Plant a session cookie before the victim signs in | The planted identifier never becomes a signed-in session | 2 |
| **Tokens** | | | |
| 15 | Token with `alg: none`, or HS256 signed with the public key | `401` | 2 |
| 16 | Use an ID token as an access token | `401` | 2 |
| 17 | Use a refresh token twice, one after the other | `invalid_grant`, and the newest token stops working | 3 |
| 18 | Use a refresh token in 50 simultaneous requests | One success at most, and the grant ends revoked | 3 |
| 19 | Refresh after sign-out, deactivation or password change | `invalid_grant` | 3, 4, 5 |
| 20 | Use the access token at userinfo after sign-out | `401` | 3 |
| 21 | Sign the user out from another site, with no hint or with another session's hint | Confirmation page | 3 |
| **Password recovery** | | | |
| 28 | Find out which e-mails exist through the forgotten password page | No difference, because the `Server` does not look the account up | 4 |
| 29 | Use a reset link twice, in 50 simultaneous requests, after it expires, after a newer one was sent, or in another tenant | One success at most | 4 |
| 30 | Ask for a reset with a forged `Host` header, so that the link points to another site | The link uses the configured address | 4 |
| 31 | Fill someone's inbox with reset e-mails | 3 per hour at most | 4 |
| 32 | Keep using a stolen session or refresh token after the owner resets the password | `401` and `invalid_grant` | 4 |
| **Accounts and secrets** | | | |
| 22 | Find out which e-mails exist from the message, the status or the amount of work done | No difference | 6 |
| 23 | Guess passwords or client secrets from one address | `429` | 6 |
| 24 | Guess one account's password from many addresses | Blocked by the per-account limit, while a browser that signed in before still works | 6 |
| 25 | Read the database looking for a usable key, token, reset link or secret | None is usable | 6 |
| 26 | Add an endpoint and forget to protect it | A test that lists every endpoint of both web processes fails | 1 |

Row 22 is tested by counting password hash operations, because timing assertions are unreliable in CI. The measured times go in the README.

## 13. Abuse limits

| Limit | Value | Scope |
|---|---|---|
| Requests to sign-in, token, revocation and password recovery | 60 per minute | IP address, in memory |
| Reset e-mails | 3 per hour | E-mail, in the database |
| Failed sign-ins | 5 in 15 minutes | E-mail and IP address, in the database |
| Failed sign-ins | 50 in 1 hour | E-mail, in the database |
| Password hashes at the same time | Twice the number of processors | Server |

- Failures are counted for e-mails that do not exist too. Otherwise, being blocked would reveal that an account exists.
- A blocked attempt gets the same message as a wrong password.
- An unknown e-mail still verifies a password against a fixed hash.
- The IP address comes from forwarded headers only when the proxy is listed in the configuration.
- New passwords have 15 to 128 characters, with no composition rules, and are checked against a bundled list of common passwords and against the user's own e-mail and name. The minimum and the list follow [NIST SP 800-63B-4](https://pages.nist.gov/800-63-4/sp800-63b.html), which asks for 15 characters when the password is the only factor.
- After a successful sign-in, the browser keeps a protected cookie naming that account. With it, the browser is exempt from the 50-failure limit, but not from the others.

**Accepted trade-off:** an attacker who never stops guessing can keep someone from signing in on a **new** browser for as long as the attack lasts. The browsers that person already uses, and existing sessions, are not affected.

**Known limitation:** the in-memory limit applies per server instance.

## 14. Data model

| Table | Main columns | Key constraints |
|---|---|---|
| `tenants` | `id`, `slug`, `name` | Unique `slug` |
| `users` | `id`, `tenant_id`, `email`, `email_verified`, `name`, `password_hash`, `active` | Unique (`tenant_id`, `email`), case-insensitive |
| `clients` | `id`, `tenant_id`, `client_id`, `type`, `secret_hash`, `require_pkce`, `grant_types`, `scopes`, `api_audience`, `active` | Unique (`tenant_id`, `client_id`); a public client has PKCE and no secret |
| `client_uris` | `client_id`, `kind`, `uri` | `kind` is `redirect` or `post_logout` |
| `sessions` | `id`, `token_hash`, `user_id`, `authenticated_at`, `expires_at`, `revoked_at` | Unique `token_hash` |
| `grants` | `id`, `user_id`, `client_id`, `session_id`, `scopes`, `authenticated_at`, `expires_at`, `revoked_at` | |
| `authorization_codes` | `grant_id`, `code_hash`, `redirect_uri`, `code_challenge`, `nonce`, `expires_at`, `consumed_at` | One per grant; unique `code_hash` |
| `refresh_tokens` | `id`, `grant_id`, `token_hash`, `expires_at`, `consumed_at` | One unconsumed per grant; unique `token_hash` |
| `signing_keys` | `kid`, `public_key`, `private_key_encrypted`, `status`, `activates_at`, `retired_at` | One active per tenant |
| `failed_logins` | `email_hash`, `ip_address`, `occurred_at` | Deleted after 24 hours |
| `emails` | `id`, `kind`, `recipient`, `attempts`, `next_attempt_at`, `sent_at`, `created_at` | `kind` is `password_reset`, `password_changed` or `test`. Deleted after 24 hours |
| `password_resets` | `token_hash`, `user_id`, `expires_at`, `consumed_at` | One unconsumed per user; unique `token_hash` |
| `server_keys` | `id`, `key_encrypted` | Survives restarts; encrypted with the master key |

Every table except `tenants` and `server_keys` has a `tenant_id`, which is part of its foreign keys. A grant is deleted 30 days after it expires, with its codes and tokens. A session is deleted 30 days after it expires, once it has no grants left.

## 15. Testing

- Integration tests send HTTP requests to the real server, with PostgreSQL in Testcontainers. In-memory databases are not used.
- Tests connect with the restricted role of the process they exercise, never the owner.
- Each attack test includes the same request without the attack, to prove that it would have worked.
- The sample application signs in with Microsoft's handler alone, which shows that a standard .NET client works. That handler does not refresh tokens, so the sample adds a small, documented step: it refreshes when the access token expires and signs the user out when the provider refuses.

### Conformance

- CI runs the OpenID Foundation suite, plan `oidcc-basic-certification-test-plan`, from its public Docker images. The version is pinned.
- The suite fills in the sign-in page by itself.
- Modules that fail are listed in a versioned file with the reason. CI breaks if a module outside the list fails, **or if one on the list starts passing**, so the list is always accurate.
- The first run happens in milestone 2, not at the end. Each milestone shortens the list.
- The suite uses its own tenant, with confidential clients that do not require PKCE. It does not exist in the sample data.

### Security of the repository

- CI scans the history for secrets from the first commit, and dependencies for known vulnerabilities.
- Logs never contain passwords, tokens, codes, cookies or authentication bodies. A test signs in and searches the logs for them.

## 16. Milestones

| # | Delivers | Done when |
|---|---|---|
| 0 | Skeleton, Compose, CI, health checks | Starts with one command and CI passes |
| 1 | `Api` and `Worker`, tenants, users, clients, encrypted keys, discovery, JWKS, e-mail delivery | Attacks 5, 6, 26 and 27 pass; an e-mail queued while the mail server is down arrives when it returns |
| 2 | Authorization, sign-in page, code exchange, userinfo, sample application | A script signs in to the sample application in CI; attacks 4 and 7 to 16 pass; the first conformance result is published |
| 3 | Refresh, revocation, sign-out, refresh in the sample application | Attacks 17 to 21 pass, 19 only for sign-out; revoking a grant ends the sample application's session on its next refresh |
| 4 | Password recovery | Attacks 28 to 32 pass, and 19 after a password reset |
| 5 | Client credentials and the management of users in the `Api` | Attacks 1 to 3 pass on every endpoint, and 19 after deactivation or a password set through the `Api` |
| 6 | Key rotation, abuse limits | A key rotates while a client keeps working; attacks 22 to 25 pass |
| 7 | Conformance and presentation | Every module of the plan passes or is explained; README and video are ready |

Every milestone leaves the project working. Milestones 0 to 3 form the first version worth presenting.

### v1 is complete when

- `docker compose up` starts everything with sample data.
- All attacks in section 12 are tests that pass in CI.
- The README has a five-minute quick start, the attack table with a link to each test, the conformance result, design decisions and known limitations.
- Someone who has never seen the project signs in to the sample application using only the README.
- A video of up to two minutes shows a refresh token taken from the sample application, used by an attacker script, and both sides losing access when the reuse is detected.

## 17. After v1

In this order, each one as its own design:

1. **Organizations inside a tenant.** One account can belong to several organizations. The person picks one after signing in, and the token says which. This adds the tables `organizations` and `memberships`, and changes nothing about tenant isolation.
2. **Admin panel** on top of the `Api`, with an audit log. Its design decides who is an administrator and how that person signs in.
3. Browser-only applications.
4. Passkeys and multi-factor authentication.
5. Sign-up.

## 18. Confirmed decisions

| Topic | Decision | Section |
|---|---|---|
| Protocol | Hand-written, with established cryptography libraries | 2 |
| What a tenant is | Isolated, with its own users, keys and issuer. Organizations come right after v1 | 2 |
| Processes | `Server`, `Api` and `Worker`, each with its own database role | 2, 6 |
| Data isolation | One database with row-level security | 2 |
| Sign-in page | Rendered by the server, not a single-page application | 7 |
| PKCE | Required for public clients; on by default for confidential ones | 7 |
| Applications supported | Web applications with a server. Browser-only and native ones come later | 1 |
| Refresh token reuse | Revokes that application's grant, with no grace period | 8 |
| Sign-out | Also revokes refresh tokens issued with `offline_access` | 8 |
| E-mail queue | A PostgreSQL table, without a message broker | 2, 10 |
| Password recovery | The `Server` never looks the account up; the `Worker` creates the link | 10 |
| Management API | Users only; tenants and clients come from seed data | 11 |
| Per-account limit | A continuous attack can block new browsers, but not the ones already used | 13 |
| Minimum password length | 15 characters | 13 |
| License | MIT | |

## 19. Left to the implementation plan

Class design inside each project, the Argon2id library, page styling, e-mail texts, the hostname setup that lets browser and containers share an issuer, TLS in front of the conformance suite, batch sizes and intervals for maintenance, page sizes, and package versions.
