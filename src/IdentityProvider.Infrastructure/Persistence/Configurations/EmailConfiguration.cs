using IdentityProvider.Domain.Emails;
using IdentityProvider.Domain.Tenants;
using IdentityProvider.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace IdentityProvider.Infrastructure.Persistence.Configurations;

internal sealed class EmailConfiguration : IEntityTypeConfiguration<Email>
{
    /// <summary>PostgreSQL accepts dates that .NET cannot represent.</summary>
    private const string ReadableDates = "BETWEEN '2000-01-01 00:00Z' AND '9999-01-01 00:00Z'";

    public void Configure(EntityTypeBuilder<Email> builder)
    {
        builder.ToTable("emails", table =>
        {
            table.HasCheckConstraint("ck_emails_kind", $"kind IN ({EnumText<EmailKind>.SqlList})");
            table.HasCheckConstraint("ck_emails_sent_at", "sent_at IS NULL OR next_attempt_at IS NULL");

            // A row that the Worker cannot read, or cannot update, would stay first in line and block its tenant.
            table.HasCheckConstraint(
                "ck_emails_attempts",
                $"attempts BETWEEN 0 AND {Email.MaxAttempts} AND (attempts < {Email.MaxAttempts} OR next_attempt_at IS NULL)");
            table.HasCheckConstraint(
                "ck_emails_dates", $"next_attempt_at {ReadableDates} AND created_at {ReadableDates}");
        });

        builder.Property(email => email.Id).ValueGeneratedNever();
        builder.Property(email => email.Recipient).HasMaxLength(User.MaxEmailLength);
        builder.HasIndex(email => new { email.TenantId, email.NextAttemptAt })
            .HasFilter("next_attempt_at IS NOT NULL").HasDatabaseName("ix_emails_waiting");
        builder.HasOne<Tenant>().WithMany().HasForeignKey(email => email.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}
