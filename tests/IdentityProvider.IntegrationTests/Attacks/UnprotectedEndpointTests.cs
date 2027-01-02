using System.Net;
using IdentityProvider.Infrastructure.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace IdentityProvider.IntegrationTests.Attacks;

/// <summary>Attack 26: someone adds an endpoint and forgets to protect it.</summary>
public class UnprotectedEndpointTests
{
    /// <summary>Every endpoint and who can use it. A new endpoint fails these tests until it is added here.</summary>
    private static readonly string[] ServerEndpoints =
    [
        "* /health/live: public",
        "* /health/ready: public",
        "GET /t/{slug}/.well-known/jwks.json: public",
        "GET /t/{slug}/.well-known/openid-configuration: public"
    ];

    private static readonly string[] ApiEndpoints =
    [
        "* /health/live: public",
        "* /health/ready: public"
    ];

    [Fact]
    public Task Server_has_only_the_listed_endpoints() => AssertEndpointsAsync<Server.Program>(ServerEndpoints);

    [Fact]
    public Task Api_has_only_the_listed_endpoints() => AssertEndpointsAsync<Api.Program>(ApiEndpoints);

    [Theory]
    [InlineData("/forgotten", HttpStatusCode.Unauthorized)]
    [InlineData("/public", HttpStatusCode.OK)]
    [InlineData("/missing", HttpStatusCode.NotFound)]
    [InlineData("/middleware", HttpStatusCode.NotFound)]
    public async Task An_endpoint_is_closed_unless_marked_as_public(string path, HttpStatusCode expected)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddClosedEndpoints();

        await using var app = builder.Build();
        app.MapGet("/forgotten", () => "secret");
        app.MapGet("/public", () => "public").AllowAnonymous();
        app.Map("/middleware", branch => branch.Run(context => context.Response.WriteAsync("secret")));
        await app.StartAsync(TestContext.Current.CancellationToken);

        var response = await app.GetTestClient().GetAsync(path, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(expected, response.StatusCode);
        Assert.DoesNotContain("secret", body);
    }

    private static async Task AssertEndpointsAsync<TProgram>(string[] expected) where TProgram : class
    {
        await using var factory = new WebProcessFactory<TProgram>("Host=127.0.0.1;Port=1;Username=test;Password=test");

        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .Cast<RouteEndpoint>()
            .Select(endpoint => $"{Methods(endpoint)} {endpoint.RoutePattern.RawText}: {Access(endpoint)}");

        Assert.Equal(expected.Order(), endpoints.Order());
        Assert.NotNull(await factory.Services.GetRequiredService<IAuthorizationPolicyProvider>().GetFallbackPolicyAsync());
    }

    private static string Methods(Endpoint endpoint) =>
        string.Join(",", endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["*"]);

    // An endpoint with ShortCircuit answers before the authorization runs. Its metadata type is internal.
    private static string Access(Endpoint endpoint) =>
        endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null
        || endpoint.Metadata.Any(item => item.GetType().Name == "ShortCircuitMetadata")
            ? "public"
            : endpoint.Metadata.GetMetadata<IAuthorizeData>()?.Policy ?? "closed";
}
