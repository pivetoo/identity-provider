namespace IdentityProvider.IntegrationTests;

public class PublicUrlTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("idp.example")]
    [InlineData("http://idp.example")]
    [InlineData("https://idp.example/")]
    [InlineData("https://idp.example/path")]
    [InlineData("https://idp.example?query")]
    [InlineData("https://user:password@idp.example")]
    [InlineData("https://IDP.example")]
    [InlineData("ftp://idp.example")]
    public async Task Server_refuses_to_start_with_an_unsafe_public_url(string? url)
    {
        await using var factory = Create(url);

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("'PublicUrl'", error.ToString());
    }

    [Theory]
    [InlineData("https://idp.example")]
    [InlineData("https://idp.example:8443")]
    [InlineData("http://localhost:8090")]
    [InlineData("http://127.0.0.1:8090")]
    public async Task Server_accepts_https_and_local_urls(string url)
    {
        await using var factory = Create(url);

        using var client = factory.CreateClient();
    }

    private static WebProcessFactory<Server.Program> Create(string? url) =>
        new("Host=127.0.0.1;Port=1;Username=test;Password=test", settings: new() { ["PublicUrl"] = url });
}
