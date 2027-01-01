using Microsoft.EntityFrameworkCore;

namespace IdentityProvider.Infrastructure.Persistence;

/// <summary>The database role of each process. Their permissions are granted by the migrations.</summary>
internal static class ProcessRoles
{
    public const string Server = "identity_server";
    public const string Api = "identity_api";
    public const string Worker = "identity_worker";

    /// <summary>Creates the role if it is missing, and sets its password.</summary>
    public static async Task EnsureAsync(ProviderDbContext context, string role, string password)
    {
        await context.Database.OpenConnectionAsync();

        var canSkipIsolation = await context.Database
            .SqlQuery<bool?>($"SELECT rolsuper OR rolbypassrls AS \"Value\" FROM pg_roles WHERE rolname = {role}")
            .SingleOrDefaultAsync();

        if (canSkipIsolation == true)
        {
            throw new InvalidOperationException($"Database role '{role}' must not skip row-level security.");
        }

        // These commands do not accept parameters, so PostgreSQL itself quotes the values.
        var command = canSkipIsolation is null ? "CREATE ROLE %I LOGIN PASSWORD %L" : "ALTER ROLE %I LOGIN PASSWORD %L";
        var sql = await context.Database
            .SqlQuery<string>($"SELECT format({command}, {role}, {password}) AS \"Value\"")
            .SingleAsync();

        await context.Database.ExecuteSqlRawAsync(sql.Replace("{", "{{").Replace("}", "}}"));
    }
}
