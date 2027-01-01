using IdentityProvider.Domain.Tenants;

namespace IdentityProvider.UnitTests;

public class TenantTests
{
    [Theory]
    [InlineData("acme")]
    [InlineData("acme-2")]
    [InlineData("7")]
    public void Slug_accepts_lowercase_letters_digits_and_hyphens(string slug) => Assert.True(Tenant.IsValidSlug(slug));

    [Theory]
    [InlineData("")]
    [InlineData("Acme")]
    [InlineData("acme ")]
    [InlineData("acme\n")]
    [InlineData("acme\0")]
    [InlineData("-acme")]
    [InlineData("acme-")]
    [InlineData("ac--me")]
    [InlineData("acme/globex")]
    [InlineData("acmé")]
    public void Slug_rejects_everything_else(string slug)
    {
        Assert.False(Tenant.IsValidSlug(slug));
        Assert.Throws<ArgumentException>(() => new Tenant(Guid.NewGuid(), slug, "Acme"));
    }

    [Fact]
    public void Slug_has_a_maximum_length()
    {
        Assert.True(Tenant.IsValidSlug(new string('a', 63)));
        Assert.False(Tenant.IsValidSlug(new string('a', 64)));
    }
}
