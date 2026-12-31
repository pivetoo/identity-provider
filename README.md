# Identity Provider

An OpenID Connect provider for .NET that serves several isolated tenants from one deployment, built to stay secure under attack.

**Status:** early development. Only the project skeleton and health checks exist; nobody can sign in yet. See the [design document](docs/specs/2026-12-31-identity-provider-design.md) for what is being built and why.

> This is a study project. It must not be used to protect real accounts. For a real product, use an established provider.

## Run

Requires Docker.

```sh
docker compose up --build
```

| Address | Answers |
|---|---|
| http://localhost:8090/health/live | `200` while the server is running |
| http://localhost:8090/health/ready | `200` when PostgreSQL is reachable, `503` otherwise |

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
| `IdentityProvider.Server` | HTTP endpoints |
| `IdentityProvider.Domain` | Validation and state rules, with no infrastructure dependencies |
| `IdentityProvider.Infrastructure` | Database access |

## License

[MIT](LICENSE)
