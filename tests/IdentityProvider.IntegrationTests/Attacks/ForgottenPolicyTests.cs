using Npgsql;

namespace IdentityProvider.IntegrationTests.Attacks;

/// <summary>Attack 6: someone adds a table and forgets what isolates it.</summary>
[Collection(nameof(TestDatabase))]
[Trait("Requires", "Docker")]
public class ForgottenPolicyTests(TestDatabase database)
{
    /// <summary>Lists everything in the database that could show one tenant's rows to another.</summary>
    private const string Problems =
        """
        WITH tables AS (
            SELECT c.oid, relname, relrowsecurity AND relforcerowsecurity AS secured,
                (SELECT attnum FROM pg_attribute WHERE attrelid = c.oid AND attname = 'tenant_id' AND attnotnull) AS tenant
            FROM pg_class c JOIN pg_namespace n ON n.oid = relnamespace
            WHERE relkind IN ('r', 'p', 'v', 'm', 'f') AND nspname <> 'information_schema' AND nspname NOT LIKE 'pg\_%'
        )
        SELECT relname || ': no tenant' FROM tables WHERE tenant IS NULL
        UNION ALL
        SELECT relname || ': row-level security is not enabled and forced' FROM tables WHERE NOT secured
        UNION ALL
        SELECT relname || ': not exactly the tenant policy' FROM tables
        WHERE ARRAY(
            SELECT concat_ws(' ', polcmd, polpermissive, polroles::text, pg_get_expr(polqual, polrelid), pg_get_expr(polwithcheck, polrelid))
            FROM pg_policy WHERE polrelid = tables.oid
        ) <> ARRAY['* t {0} (tenant_id = (NULLIF(current_setting(''identity.tenant_id''::text, true), ''''::text))::uuid)']
        UNION ALL
        SELECT source.relname || ': ' || conname || ' does not include the tenant'
        FROM pg_constraint JOIN tables source ON source.oid = conrelid JOIN tables target ON target.oid = confrelid
        WHERE contype = 'f' AND target.tenant IS NOT NULL AND NOT (source.tenant = ANY (conkey) AND target.tenant = ANY (confkey))
        UNION ALL
        SELECT proname || ': runs with the permissions of its owner'
        FROM pg_proc JOIN pg_namespace n ON n.oid = pronamespace
        WHERE prosecdef AND nspname <> 'information_schema' AND nspname NOT LIKE 'pg\_%'
        """;

    private const string Table = "CREATE TABLE forgotten (tenant_id uuid NOT NULL, user_id uuid);";
    private const string Secured =
        "ALTER TABLE forgotten ENABLE ROW LEVEL SECURITY; ALTER TABLE forgotten FORCE ROW LEVEL SECURITY;";
    private const string Policy =
        """
        CREATE POLICY tenant_isolation ON forgotten
            USING (tenant_id = NULLIF(current_setting('identity.tenant_id', true), '')::uuid);
        """;

    [Fact]
    public async Task Only_the_known_tables_are_not_isolated()
    {
        // Every process can read the list of tenants. The history belongs to the migration tool, and no process reads it.
        Assert.Equal(["migrations_history", "tenants"], (await FindProblemsAsync("")).Keys.Order());
    }

    [Theory]
    [InlineData(Table, "row-level security is not enabled and forced")]
    [InlineData(Table + "ALTER TABLE forgotten ENABLE ROW LEVEL SECURITY;" + Policy, "row-level security is not enabled and forced")]
    [InlineData(Table + Secured, "not exactly the tenant policy")]
    [InlineData(Table + Secured + "CREATE POLICY everyone ON forgotten USING (true);", "not exactly the tenant policy")]
    [InlineData(Table + Secured + Policy + "CREATE POLICY support ON forgotten FOR SELECT USING (true);", "not exactly the tenant policy")]
    [InlineData("CREATE TABLE forgotten (user_id uuid);" + Secured, "no tenant")]
    [InlineData("CREATE MATERIALIZED VIEW forgotten AS SELECT tenant_id, email FROM users;", "no tenant")]
    [InlineData("CREATE VIEW forgotten AS SELECT tenant_id, email FROM users;", "no tenant")]
    [InlineData("CREATE TABLE forgotten (tenant_id uuid NOT NULL, client_id uuid REFERENCES clients (id));" + Secured + Policy, "forgotten_client_id_fkey does not include the tenant")]
    [InlineData("CREATE FUNCTION forgotten() RETURNS bigint LANGUAGE sql SECURITY DEFINER AS 'SELECT count(*) FROM users';", "runs with the permissions of its owner")]
    public async Task A_forgotten_protection_is_found(string change, string problem) =>
        Assert.Contains(problem, (await FindProblemsAsync(change))["forgotten"]);

    [Fact]
    public async Task A_protected_table_has_no_problem() =>
        Assert.DoesNotContain("forgotten", (await FindProblemsAsync(Table + Secured + Policy)).Keys);

    /// <summary>Makes the change, looks for problems and undoes the change.</summary>
    private async Task<Dictionary<string, string[]>> FindProblemsAsync(string change)
    {
        await using var connection = new NpgsqlConnection(database.Owner);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);

        if (change.Length > 0)
        {
            await using var command = new NpgsqlCommand(change, connection);
            await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        await using var query = new NpgsqlCommand(Problems, connection);
        await using var reader = await query.ExecuteReaderAsync(TestContext.Current.CancellationToken);

        var problems = new List<string[]>();
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            problems.Add(reader.GetString(0).Split(": ", 2));
        }

        return problems.GroupBy(problem => problem[0], problem => problem[1])
            .ToDictionary(group => group.Key, group => group.ToArray());
    }
}
