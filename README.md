# Identity Provider

An OpenID Connect provider for .NET that serves several isolated tenants from one deployment, built to stay secure under attack.

**Status:** early development. Only the project skeleton exists; nobody can sign in yet. See the [design document](docs/specs/2026-12-31-identity-provider-design.md) for what is being built and why.

> This is a study project. It must not be used to protect real accounts. For a real product, use an established provider.

## Test

Requires the .NET 10 SDK.

```sh
dotnet test
```

## Structure

| Project | Responsibility |
|---|---|
| `IdentityProvider.Server` | HTTP endpoints |
| `IdentityProvider.Domain` | Validation and state rules, with no infrastructure dependencies |
| `IdentityProvider.Infrastructure` | Database access |

## License

[MIT](LICENSE)
