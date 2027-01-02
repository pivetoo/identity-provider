using IdentityProvider.Domain.Tenants;
using IdentityProvider.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace IdentityProvider.Infrastructure.Persistence.Configurations;

internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        // With the unique index below, this makes e-mails unique regardless of case.
        builder.ToTable("users", table => table.HasCheckConstraint("ck_users_email", "email = lower(email)"));

        builder.Property(user => user.Id).ValueGeneratedNever();
        builder.Property(user => user.Email).HasMaxLength(User.MaxEmailLength);
        // A default lets the Api create users without permission to write this column.
        builder.Property(user => user.EmailVerified).HasDefaultValue(false);
        builder.HasIndex(user => new { user.TenantId, user.Email }).IsUnique();
        builder.HasOne<Tenant>().WithMany().HasForeignKey(user => user.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}
