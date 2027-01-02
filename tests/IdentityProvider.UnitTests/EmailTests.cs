using IdentityProvider.Domain.Emails;

namespace IdentityProvider.UnitTests;

public class EmailTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Is_due_as_soon_as_it_is_created()
    {
        var email = Create();

        Assert.Equal(Now, email.NextAttemptAt);
        Assert.Equal(0, email.Attempts);
        Assert.Null(email.SentAt);
    }

    [Fact]
    public void Is_tried_again_after_1_5_15_and_60_minutes_and_then_abandoned()
    {
        var email = Create();
        var now = Now;

        foreach (var minutes in new[] { 1, 5, 15, 60 })
        {
            email.StartAttempt(now);

            Assert.Equal(now.AddMinutes(minutes), email.NextAttemptAt);
            now = now.AddMinutes(minutes);
        }

        email.StartAttempt(now);

        Assert.Equal(5, email.Attempts);
        Assert.Null(email.NextAttemptAt);
        Assert.Null(email.SentAt);
        Assert.Throws<InvalidOperationException>(() => email.StartAttempt(now.AddDays(1)));
    }

    [Fact]
    public void Cannot_be_tried_before_its_time()
    {
        var email = Create();
        email.StartAttempt(Now);

        Assert.Throws<InvalidOperationException>(() => email.StartAttempt(Now.AddSeconds(59)));
        Assert.Equal(1, email.Attempts);
    }

    [Fact]
    public void Is_not_tried_again_after_it_is_sent()
    {
        var email = Create();
        email.StartAttempt(Now);

        email.MarkSent(Now.AddSeconds(1));

        Assert.Equal(Now.AddSeconds(1), email.SentAt);
        Assert.Null(email.NextAttemptAt);
        Assert.Throws<InvalidOperationException>(() => email.StartAttempt(Now.AddDays(1)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("maria")]
    [InlineData("maria@example.com\r\nBcc: other@example.com")]
    public void Refuses_an_invalid_recipient(string recipient) =>
        Assert.Throws<ArgumentException>(() => Create(recipient));

    private static Email Create(string recipient = "maria@example.com") =>
        new(Guid.CreateVersion7(), Guid.CreateVersion7(), EmailKind.Test, recipient, Now);
}
