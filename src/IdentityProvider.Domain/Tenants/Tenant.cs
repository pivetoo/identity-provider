using System.Text.RegularExpressions;

namespace IdentityProvider.Domain.Tenants;

public sealed partial class Tenant
{
    public const int MaxSlugLength = 63;

    public Tenant(Guid id, string slug, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        Id = id;
        Slug = IsValidSlug(slug) ? slug : throw new ArgumentException(
            $"Slug '{slug}' must have up to {MaxSlugLength} lowercase letters, digits and single hyphens.", nameof(slug));
        Name = name;
    }

    public Guid Id { get; private set; }

    /// <summary>Identifies the tenant in every URL. It is part of the issuer, so it never changes.</summary>
    public string Slug { get; private set; }

    public string Name { get; private set; }

    public static bool IsValidSlug(string slug) => slug.Length <= MaxSlugLength && SlugPattern().IsMatch(slug);

    // \z and not $, which also matches before a final line break.
    [GeneratedRegex(@"^[a-z0-9]+(-[a-z0-9]+)*\z")]
    private static partial Regex SlugPattern();
}
