using IdentityProvider.Domain.Users;

namespace IdentityProvider.UnitTests;

public class UserTests
{
    [Fact]
    public void Email_is_stored_in_lowercase() =>
        Assert.Equal("maria@acme.example", User.NormalizeEmail("Maria@Acme.EXAMPLE"));

    [Theory]
    [InlineData("")]
    [InlineData("maria")]
    [InlineData("@acme.example")]
    [InlineData("maria@")]
    [InlineData("maria@acme@example")]
    [InlineData("maria @acme.example")]
    [InlineData("<maria@acme.example>")]
    [InlineData("other>,<maria@acme.example")]
    [InlineData("maria@acme.example\r\nBcc: other@acme.example")]
    public void Email_rejects_addresses_that_cannot_receive_mail(string email) =>
        Assert.Throws<ArgumentException>(() => User.NormalizeEmail(email));

    [Fact]
    public void Email_has_a_maximum_length() =>
        Assert.Throws<ArgumentException>(() => User.NormalizeEmail(new string('a', 250) + "@a.example"));
}
