using IdentityProvider.Infrastructure.Keys;

namespace IdentityProvider.IntegrationTests;

public class MailSettingsTests
{
    [Theory]
    [InlineData("Mail:Host", null)]
    [InlineData("Mail:From", null)]
    [InlineData("Mail:From", "no-reply")]
    [InlineData("Mail:Port", "smtp")]
    [InlineData("Mail:Port", "0")]
    [InlineData("Mail:Port", "70000")]
    [InlineData("Mail:Security", "Auto")]
    [InlineData("Mail:Security", "StartTlsWhenAvailable")]
    [InlineData("Mail:Security", "7")]
    public void Worker_refuses_to_start_with_a_bad_setting(string name, string? value)
    {
        var error = Assert.Throws<InvalidOperationException>(() => Start(new() { [name] = value }));

        Assert.Contains($"'{name}'", error.Message);
    }

    [Fact]
    public void A_user_name_needs_a_password()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Start(new() { ["Mail:Username"] = "identity" }));

        Assert.Contains("'Mail:Password'", error.Message);
    }

    [Fact]
    public void Only_the_server_and_the_sender_are_required() => Start([]);

    private static void Start(Dictionary<string, string?> changes)
    {
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Postgres"] = "Host=127.0.0.1;Port=1;Username=test;Password=test",
            ["MasterKey"] = SigningKeyProtector.SampleMasterKey,
            ["Mail:Host"] = "mail.example.com",
            ["Mail:From"] = "no-reply@example.com"
        };

        foreach (var (name, value) in changes)
        {
            settings[name] = value;
        }

        using var worker = new TestWorker(settings);
    }
}
