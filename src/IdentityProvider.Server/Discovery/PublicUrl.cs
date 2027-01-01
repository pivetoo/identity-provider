namespace IdentityProvider.Server.Discovery;

/// <summary>
/// The address that people and applications use. It comes from configuration because the request's Host header can be
/// forged, and every token carries an issuer built from it.
/// </summary>
internal sealed record PublicUrl(string Value)
{
    private const string Setting = "PublicUrl";

    public static PublicUrl FromConfiguration(IConfiguration configuration)
    {
        var value = configuration[Setting];

        return value is not null && IsValid(value)
            ? new PublicUrl(value)
            : throw new InvalidOperationException(
                $"Setting '{Setting}' must be an address such as https://idp.example, in lowercase and with nothing after "
                    + "the host and port. HTTP is only accepted for this machine.");
    }

    /// <summary>The identifier of the tenant in tokens. Applications compare it character by character.</summary>
    public string IssuerOf(string slug) => $"{Value}/t/{slug}";

    private static bool IsValid(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var url)
        && (url.Scheme == Uri.UriSchemeHttps || (url.Scheme == Uri.UriSchemeHttp && url.IsLoopback))
        && url.UserInfo.Length == 0
        && url.GetLeftPart(UriPartial.Authority) == value;
}
