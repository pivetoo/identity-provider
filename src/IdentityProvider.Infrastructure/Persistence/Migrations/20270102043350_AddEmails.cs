using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace IdentityProvider.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEmails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "emails",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    recipient = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_emails", x => x.id);
                    table.CheckConstraint("ck_emails_attempts", "attempts BETWEEN 0 AND 5 AND (attempts < 5 OR next_attempt_at IS NULL)");
                    table.CheckConstraint("ck_emails_dates", "next_attempt_at BETWEEN '2000-01-01 00:00Z' AND '9999-01-01 00:00Z' AND created_at BETWEEN '2000-01-01 00:00Z' AND '9999-01-01 00:00Z'");
                    table.CheckConstraint("ck_emails_kind", "kind IN ('password_reset', 'password_changed', 'test')");
                    table.CheckConstraint("ck_emails_sent_at", "sent_at IS NULL OR next_attempt_at IS NULL");
                    table.ForeignKey(
                        name: "fk_emails_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_emails_waiting",
                table: "emails",
                columns: new[] { "tenant_id", "next_attempt_at" },
                filter: "next_attempt_at IS NOT NULL");

            // The Server only queues. It has no permission to read what is waiting, and the Api has none at all.
            migrationBuilder.Sql(
                """
                ALTER TABLE emails ENABLE ROW LEVEL SECURITY;
                ALTER TABLE emails FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON emails
                    USING (tenant_id = NULLIF(current_setting('identity.tenant_id', true), '')::uuid);

                GRANT INSERT ON emails TO identity_server;
                GRANT SELECT, INSERT, UPDATE (attempts, next_attempt_at, sent_at), DELETE ON emails TO identity_worker;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "emails");
        }
    }
}
