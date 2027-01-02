using Npgsql;
using NpgsqlTypes;

namespace MicroCommerce.AppHost;

/// <summary>A service's own database, and the two ways to say where it is and how to sign in there.</summary>
internal sealed record ServiceDatabase(
    IResourceBuilder<PostgresDatabaseResource> Database, ReferenceExpression Uri, ReferenceExpression ConnectionString);

/// <summary>Database per service: each has a login of its own too, so that no other service's login can read it (037 SR-001).</summary>
internal static class ServiceDatabases
{
    /// <summary>
    /// Adds "{service}-db", owned by the login "{service}". In the cluster, PostgreSQL makes both itself the first time that it
    /// starts, with deploy/k8s/infra/postgres/databases.sh, which finds the passwords in its environment.
    /// </summary>
    /// <param name="postgres">The server.</param>
    /// <param name="service">Who it is for.</param>
    /// <param name="extension">What only a superuser may add to the database, so the service can't do it itself.</param>
    public static ServiceDatabase AddServiceDatabase(this IResourceBuilder<PostgresServerResource> postgres, string service, string? extension = null)
    {
        var database = postgres.AddDatabase($"{service}-db");
        var secret = postgres.ApplicationBuilder.AddGeneratedSecret($"{service}-db-password");
        if (postgres.ApplicationBuilder.ExecutionContext.IsPublishMode)
            postgres.WithEnvironment($"{service.ToUpperInvariant()}_DB_PASSWORD", secret);

        var password = secret.Resource;
        var server = postgres.Resource.PrimaryEndpoint;
        var (host, port) = (server.Property(EndpointProperty.Host), server.Property(EndpointProperty.Port));
        return new(
            database.WithOwner(service, password, extension),
            ReferenceExpression.Create($"postgresql://{service}:{password}@{host}:{port}/{database.Resource.DatabaseName}"),
            ReferenceExpression.Create($"Host={host};Port={port};Username={service};Password={password};Database={database.Resource.DatabaseName}"));
    }

    /// <summary>A secret that is made up once and then kept in the user secrets.</summary>
    public static IResourceBuilder<ParameterResource> AddGeneratedSecret(this IDistributedApplicationBuilder builder, string name) =>
        builder.AddParameter(name, new GenerateParameterDefault { MinLength = 24, Special = false }, secret: true, persist: true);

    /// <summary>Whatever waits for the database also waits for this. It runs at every start, so a changed password counts.</summary>
    private static IResourceBuilder<PostgresDatabaseResource> WithOwner(
        this IResourceBuilder<PostgresDatabaseResource> database, string login, ParameterResource password, string? extension) =>
        database.OnResourceReady(async (resource, _, ct) =>
        {
            await using var connection = new NpgsqlConnection(await resource.ConnectionStringExpression.GetValueAsync(ct));
            await connection.OpenAsync(ct);
            // These statements take no parameters, so PostgreSQL itself quotes the names and the password.
            await using var quote = new NpgsqlCommand(
                """
                SELECT format('CREATE ROLE %I LOGIN', $1) WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = $1)
                UNION ALL SELECT format('ALTER ROLE %I PASSWORD %L', $1, $2)
                UNION ALL SELECT format('ALTER DATABASE %I OWNER TO %I', $3, $1)
                UNION ALL SELECT format('REVOKE CONNECT ON DATABASE %I FROM PUBLIC', $3)
                UNION ALL SELECT format('CREATE EXTENSION IF NOT EXISTS %I', $4) WHERE $4 IS NOT NULL
                """, connection);
            quote.Parameters.Add(new() { Value = login });
            quote.Parameters.Add(new() { Value = await password.GetValueAsync(ct) });
            quote.Parameters.Add(new() { Value = resource.DatabaseName });
            quote.Parameters.Add(new() { Value = (object?)extension ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            var statements = new List<string>();
            await using (var reader = await quote.ExecuteReaderAsync(ct))
            {
                while (await reader.ReadAsync(ct)) statements.Add(reader.GetString(0));
            }

            foreach (var statement in statements)
            {
                await using var command = new NpgsqlCommand(statement, connection);
                await command.ExecuteNonQueryAsync(ct);
            }
        });
}
