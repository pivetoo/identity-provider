using IdentityProvider.Infrastructure.Keys;

namespace IdentityProvider.IntegrationTests;

public class MasterKeyTests
{
    private const string Postgres = "Host=127.0.0.1;Port=1;Username=test;Password=test";
    private const string TooShort = "c2hvcnRfc2VjcmV0";

    [Theory]
    [InlineData("Development", null)]
    [InlineData("Development", "not_base64_secret!")]
    [InlineData("Development", TooShort)]
    [InlineData("Production", null)]
    [InlineData("Production", SigningKeyProtector.SampleMasterKey)]
    [InlineData("Staging", SigningKeyProtector.SampleMasterKey)]
    [InlineData("Production", SigningKeyProtector.SampleMasterKey + "\n")]
    [InlineData("Production", " " + SigningKeyProtector.SampleMasterKey)]
    [InlineData("Production", "c2FtcGxlIG1hc3RlciBrZXksIG5vdCBhIHNlY3JldCF=")] // Other unused bits, same key.
    public async Task Server_refuses_to_start_with_a_bad_master_key(string environment, string? masterKey)
    {
        await using var factory = new WebProcessFactory<Server.Program>(
            Postgres, environment, new() { ["MasterKey"] = masterKey });

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient()).ToString();

        AssertExplains(error, masterKey);
    }

    [Theory]
    [InlineData("Development", null)]
    [InlineData("Production", "not_base64_secret!")]
    [InlineData("Production", SigningKeyProtector.SampleMasterKey)]
    [InlineData("Production", SigningKeyProtector.SampleMasterKey + " ")]
    public async Task Worker_and_seed_refuse_to_start_with_a_bad_master_key(string environment, string? masterKey)
    {
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Postgres"] = Postgres,
            ["DOTNET_ENVIRONMENT"] = environment,
            ["MasterKey"] = masterKey
        };

        var results = await Task.WhenAll(
            WorkerProcess.RunAsync(settings), WorkerProcess.RunAsync(settings, "seed"));

        foreach (var (exitCode, output) in results)
        {
            Assert.NotEqual(0, exitCode);
            AssertExplains(output, masterKey);
        }
    }

    [Fact]
    public async Task Api_does_not_need_the_master_key()
    {
        await using var factory = new WebProcessFactory<Api.Program>(Postgres, "Production", new() { ["MasterKey"] = null });

        using var client = factory.CreateClient();
    }

    private static void AssertExplains(string error, string? masterKey)
    {
        Assert.Contains("'MasterKey'", error);

        if (masterKey is not null)
        {
            Assert.DoesNotContain(masterKey, error);
        }
    }
}
