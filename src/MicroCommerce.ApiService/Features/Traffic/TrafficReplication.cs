using ClickHouse.Driver;
using MicroCommerce.ApiService.Features.Traffic.Data;
using MicroCommerce.ApiService.Infrastructure.Data;

namespace MicroCommerce.ApiService.Features.Traffic;

/// <summary>
/// Only where the API applies migrations and has ClickHouse: once the migrations have created the Traffic tables, has ClickHouse subscribe to
/// them through PostgreSQL's logical replication (CDC, 030 research R1). It keeps retrying in the
/// background, so the API runs without ClickHouse (FR-009). ClickHouse finds PostgreSQL through the
/// <c>marketplace_postgres</c> named collection in its own configuration, so no credentials pass through here.
/// </summary>
public sealed class TrafficReplication(
    IClickHouseClient clickHouse, DatabaseMigrationStatus migrations, ILogger<TrafficReplication> logger) : BackgroundService
{
    /// <summary>The ClickHouse database that holds the copy.</summary>
    public const string Database = "traffic";

    // While nothing changes, ClickHouse polls less and less often, up to every 10 s unless told otherwise.
    // One second keeps a new view well within SC-001.
    private const string Subscribe = $"""
        CREATE DATABASE IF NOT EXISTS {Database}
        ENGINE = MaterializedPostgreSQL(marketplace_postgres)
        SETTINGS materialized_postgresql_schema = '{TrafficDbContext.Schema}',
                 materialized_postgresql_tables_list = '{ProductViewConfiguration.Table},{ProductSearchConfiguration.Table}',
                 materialized_postgresql_backoff_max_ms = 1000
        """;

    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await migrations.Applied.WaitAsync(stoppingToken);

        // The engine is experimental in ClickHouse 26.12 and has to be turned on.
        var options = new QueryOptions
        {
            CustomSettings = new Dictionary<string, object> { ["allow_experimental_database_materialized_postgresql"] = 1 },
        };

        while (true)
        {
            try
            {
                await clickHouse.ExecuteNonQueryAsync(Subscribe, options: options, cancellationToken: stoppingToken);
                logger.LogInformation("ClickHouse replicates the Traffic tables");
                return;
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(e, "Setting up ClickHouse replication failed; retrying in {RetryDelay}", RetryDelay);
            }

            await Task.Delay(RetryDelay, stoppingToken);
        }
    }
}
