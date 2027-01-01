# Identity Provider

An OpenID Connect provider for .NET that serves several isolated tenants from one deployment, built to stay secure under attack.

**Status:** early development. Tenants are isolated in the database and publish their signing keys; nobody can sign in yet. See the [design document](docs/specs/2026-12-31-identity-provider-design.md) for what is being built and why.

> This is a study project. It must not be used to protect real accounts. For a real product, use an established provider.

## Run

Requires Docker.

```sh
docker compose up --build
```

This prepares the database, creates two sample tenants from [sample/seed.json](sample/seed.json), `acme` and `globex`, and starts three processes:

| Process | Address |
|---|---|
| `Server` | http://localhost:8090 |
| `Api` | http://localhost:8091 |
| `Worker` | None. It runs in the background and has no work to do yet |

Each tenant has its own issuer and its own keys:

| Address | Answers |
|---|---|
| http://localhost:8090/t/acme/.well-known/openid-configuration | The issuer of `acme` and where its keys are. It lists only what works today, so sign-in libraries cannot use it yet |
| http://localhost:8090/t/acme/.well-known/jwks.json | The public keys of `acme` |

`Server` and `Api` also answer on `/health/live`, with `200` while the process is running, and on `/health/ready`, with `200` when PostgreSQL is reachable and `503` otherwise.

### Settings

The default values are public and for local use only. To change them, set these variables before the first start:

| Variable | Used for |
|---|---|
| `POSTGRES_PASSWORD` | The owner of the tables, used only by `migrate` and `seed` |
| `SERVER_DB_PASSWORD`, `API_DB_PASSWORD`, `WORKER_DB_PASSWORD` | The database role of each process |
| `MASTER_KEY` | Encrypting the private keys: 32 random bytes in base64. It cannot be changed later |

A password cannot contain a single quote (`'`).

### Commands

The `Worker` image has two commands, and Docker Compose runs both on every start:

| Command | Does |
|---|---|
| `migrate` | Creates or updates the tables and the database roles |
| `seed` | Creates the tenants, users and applications that are missing. It never changes the ones that exist |

## How tenants are isolated

- PostgreSQL hides every row of a tenant unless the transaction names that tenant. A query that forgets it gets nothing.
- Each process has its own database role. For example, the `Api` cannot read private keys or password hashes.
- Private keys are encrypted, and a key copied to another tenant does not decrypt.
- Endpoints are closed unless they are explicitly public.

These attacks are automated tests. The numbers are from the [design document](docs/specs/2026-12-31-identity-provider-design.md#12-attacks):

| # | Attack | Test |
|---|---|---|
| 5 | Query without a tenant, or write a row that belongs to another one | [TenantTableTests](tests/IdentityProvider.IntegrationTests/Attacks/TenantTableTests.cs) |
| 6 | Add a table and forget its policy | [ForgottenPolicyTests](tests/IdentityProvider.IntegrationTests/Attacks/ForgottenPolicyTests.cs) |
| 26 | Add an endpoint and forget to protect it | [UnprotectedEndpointTests](tests/IdentityProvider.IntegrationTests/Attacks/UnprotectedEndpointTests.cs) |
| 27 | Use the database role of one process to do another's job | [ProcessRoleTests](tests/IdentityProvider.IntegrationTests/Attacks/ProcessRoleTests.cs) |

**Known limitations**
- The tenant of a transaction is set by the application. Isolation protects against forgotten filters, not against someone who can run any SQL as one of the processes.
- PostgreSQL superusers skip row-level security. In Docker Compose the owner of the tables is one, because the PostgreSQL image creates it that way.

## Test

Requires the .NET 10 SDK. Integration tests start PostgreSQL in a container.

```sh
dotnet test
```

To run only the tests that do not need Docker:

```sh
dotnet test --filter-not-trait "Requires=Docker"
```

## Structure

| Project | Responsibility |
|---|---|
| `IdentityProvider.Server` | Web process on port 8090: issuer metadata and public keys of each tenant |
| `IdentityProvider.Api` | Web process on port 8091, with health checks only |
| `IdentityProvider.Worker` | Background process without work yet, and the `migrate` and `seed` commands |
| `IdentityProvider.Domain` | Rules of tenants, users, applications and keys. Tests reject infrastructure packages and direct use of files or the network |
| `IdentityProvider.Infrastructure` | Database, tenant isolation, encryption of keys, password hashing and health checks |

## License

[MIT](LICENSE)
