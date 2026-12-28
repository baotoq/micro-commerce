using Npgsql;

namespace MicroCommerce.AppHost;

/// <summary>Gives a service's database a login of its own, so that no other service's login can read it (037 SR-001).</summary>
internal static class DatabaseOwner
{
    /// <summary>Whatever waits for the database also waits for this. It runs at every start, so a changed password counts.</summary>
    public static IResourceBuilder<PostgresDatabaseResource> WithOwner(
        this IResourceBuilder<PostgresDatabaseResource> database, string login, ParameterResource password) =>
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
                """, connection);
            quote.Parameters.Add(new() { Value = login });
            quote.Parameters.Add(new() { Value = await password.GetValueAsync(ct) });
            quote.Parameters.Add(new() { Value = resource.DatabaseName });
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

    /// <summary>The database's address with this login in it.</summary>
    public static ReferenceExpression UriOf(this PostgresDatabaseResource database, string login, ParameterResource password)
    {
        var server = database.Parent.PrimaryEndpoint;
        return ReferenceExpression.Create(
            $"postgresql://{login}:{password}@{server.Property(EndpointProperty.Host)}:{server.Property(EndpointProperty.Port)}/{database.DatabaseName}");
    }
}
