using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace IdentityProvider.Infrastructure.Persistence.Migrations
{
    /// <summary>Makes the database itself separate the tenants, and the processes from each other.</summary>
    public partial class IsolateTenants : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var table in new[] { "users", "clients", "client_uris", "signing_keys" })
            {
                // The setting only exists inside a transaction that names its tenant. Afterwards it is missing or
                // empty, which NULLIF turns into NULL, and no row equals NULL.
                // FORCE applies the policy to the owner too. Only superusers still skip it.
                migrationBuilder.Sql(
                    $"""
                    ALTER TABLE {table} ENABLE ROW LEVEL SECURITY;
                    ALTER TABLE {table} FORCE ROW LEVEL SECURITY;
                    CREATE POLICY tenant_isolation ON {table}
                        USING (tenant_id = NULLIF(current_setting('identity.tenant_id', true), '')::uuid);
                    """);
            }

            // Where a role only needs some columns, they are listed, so a new column starts out of reach.
            migrationBuilder.Sql(
                """
                GRANT SELECT ON tenants TO identity_server, identity_api, identity_worker;

                GRANT SELECT ON users, clients, client_uris, signing_keys TO identity_server;
                GRANT UPDATE (password_hash, email_verified) ON users TO identity_server;

                GRANT SELECT (id, tenant_id, email, email_verified, name, active),
                    INSERT (id, tenant_id, email, name, password_hash, active),
                    UPDATE (password_hash, active) ON users TO identity_api;
                GRANT SELECT (kid, tenant_id, public_key, status, activates_at, retired_at) ON signing_keys TO identity_api;

                GRANT SELECT (id, tenant_id, email, active) ON users TO identity_worker;
                GRANT SELECT, INSERT, UPDATE (status, activates_at, retired_at), DELETE ON signing_keys TO identity_worker;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "REVOKE ALL ON ALL TABLES IN SCHEMA public FROM identity_server, identity_api, identity_worker;");

            foreach (var table in new[] { "users", "clients", "client_uris", "signing_keys" })
            {
                migrationBuilder.Sql(
                    $"""
                    DROP POLICY tenant_isolation ON {table};
                    ALTER TABLE {table} NO FORCE ROW LEVEL SECURITY;
                    ALTER TABLE {table} DISABLE ROW LEVEL SECURITY;
                    """);
            }
        }
    }
}
