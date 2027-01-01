# Identity Provider

An OpenID Connect provider for .NET that serves several isolated tenants from one deployment, built to stay secure under attack.

**Status:** early development. Only the three processes and their health checks exist; nobody can sign in yet. See the [design document](docs/specs/2026-12-31-identity-provider-design.md) for what is being built and why.

> This is a study project. It must not be used to protect real accounts. For a real product, use an established provider.

## Run

Requires Docker.

```sh
docker compose up --build
```

| Process | Address |
|---|---|
| `Server` | http://localhost:8090 |
| `Api` | http://localhost:8091 |
| `Worker` | None. It runs in the background and has no work to do yet |

Both addresses have two health checks:

| Path | Answers |
|---|---|
| `/health/live` | `200` while the process is running |
| `/health/ready` | `200` when PostgreSQL is reachable, `503` otherwise |

The database password is for local use only. Set `POSTGRES_PASSWORD` before the first start to choose another one. It cannot contain a single quote (`'`).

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
| `IdentityProvider.Server` | Web process on port 8090, with health checks |
| `IdentityProvider.Api` | Web process on port 8091, with health checks |
| `IdentityProvider.Worker` | Background process, with no work yet |
| `IdentityProvider.Domain` | Empty for now. Tests reject infrastructure packages and direct use of files or the network |
| `IdentityProvider.Infrastructure` | Database connection and health checks, shared by the three processes |

## License

[MIT](LICENSE)
