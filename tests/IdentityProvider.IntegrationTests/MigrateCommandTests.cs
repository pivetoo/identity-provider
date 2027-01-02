using Npgsql;

namespace IdentityProvider.IntegrationTests;

[Collection(nameof(TestDatabase))]
[Trait("Requires", "Docker")]
public class MigrateCommandTests(TestDatabase database)
{
    [Fact]
    public async Task Creates_the_tables_and_can_run_again()
    {
        var (exitCode, output) = await WorkerProcess.RunAsync(database.MigrateSettings, "migrate");

        Assert.True(exitCode == 0, output);
        Assert.Equal(
            ["client_uris", "clients", "emails", "migrations_history", "signing_keys", "tenants", "users"],
            await TestDatabase.QueryAsync(
                database.Owner, "SELECT tablename FROM pg_tables WHERE schemaname = 'public' ORDER BY 1"));
    }

    [Fact]
    public async Task Creates_process_roles_that_own_nothing_and_cannot_skip_row_level_security()
    {
        Assert.Equal(
            ["identity_api|False|False|False", "identity_server|False|False|False", "identity_worker|False|False|False"],
            await TestDatabase.QueryAsync(
                database.Superuser,
                """
                SELECT rolname, rolsuper OR rolcreaterole OR rolcreatedb OR rolreplication, rolbypassrls,
                    EXISTS (SELECT 1 FROM pg_auth_members WHERE member = pg_roles.oid)
                FROM pg_roles WHERE rolname IN ('identity_api', 'identity_server', 'identity_worker') ORDER BY 1
                """));
        Assert.Equal(
            ["identity_owner"],
            await TestDatabase.QueryAsync(
                database.Owner, "SELECT DISTINCT tableowner FROM pg_tables WHERE schemaname = 'public'"));
    }

    [Theory]
    [InlineData("ALTER ROLE identity_api BYPASSRLS", "ALTER ROLE identity_api NOBYPASSRLS")]
    [InlineData("GRANT identity_server TO identity_api", "REVOKE identity_server FROM identity_api")]
    public async Task Refuses_a_role_with_more_power_than_it_should_have(string change, string undo)
    {
        await TestDatabase.ExecuteAsync(database.Superuser, change);

        try
        {
            var (exitCode, output) = await WorkerProcess.RunAsync(database.MigrateSettings, "migrate");

            Assert.NotEqual(0, exitCode);
            Assert.Contains("identity_api", output);
        }
        finally
        {
            await TestDatabase.ExecuteAsync(database.Superuser, undo);
        }
    }

    [Fact]
    public async Task Names_the_missing_password_setting()
    {
        var settings = database.MigrateSettings;
        settings["RolePasswords:Api"] = null;

        var (exitCode, output) = await WorkerProcess.RunAsync(settings, "migrate");

        Assert.NotEqual(0, exitCode);
        Assert.Contains("RolePasswords:Api", output);
    }

    [Fact]
    public async Task Accepts_any_password_and_does_not_print_it()
    {
        var settings = database.MigrateSettings;
        settings["RolePasswords:Worker"] = "it's \\ a {0} \"secret\" password";

        try
        {
            var (exitCode, output) = await WorkerProcess.RunAsync(settings, "migrate");

            Assert.True(exitCode == 0, output);
            Assert.DoesNotContain("secret", output);

            var worker = new NpgsqlConnectionStringBuilder(database.As("identity_worker")) { Password = settings["RolePasswords:Worker"] };
            Assert.Equal(["identity_worker"], await TestDatabase.QueryAsync(worker.ConnectionString, "SELECT current_user"));
        }
        finally
        {
            await WorkerProcess.RunAsync(database.MigrateSettings, "migrate");
        }
    }
}
