using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace MicroCommerce.ServiceDefaults.Data;

/// <summary>Whether this process has brought the database schema up to date.</summary>
public sealed class DatabaseMigrationStatus
{
    public static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);

    private readonly TaskCompletionSource _applied = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Applied => _applied.Task;

    public void MarkApplied() => _applied.TrySetResult();
}

/// <summary>
/// Development and the local cluster only: applies the migrations in the
/// background and keeps retrying while the database is unreachable, so the service stays up and reports unhealthy instead of exiting.
/// Several copies can run it at once: EF Core locks the migrations.
/// </summary>
public sealed class DatabaseMigrator<TContext>(
    IServiceScopeFactory scopes,
    DatabaseMigrationStatus status,
    ILogger<DatabaseMigrator<TContext>> logger) : BackgroundService where TContext : DbContext
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (true)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<TContext>().Database.MigrateAsync(stoppingToken);
                status.MarkApplied();
                logger.LogInformation("Database migrations applied");
                return;
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(e, "Applying database migrations failed; retrying in {RetryDelay}", DatabaseMigrationStatus.RetryDelay);
            }

            await Task.Delay(DatabaseMigrationStatus.RetryDelay, stoppingToken);
        }
    }
}

/// <summary>Readiness: unhealthy until <see cref="DatabaseMigrator{TContext}"/> has applied the migrations.</summary>
public sealed class DatabaseMigrationHealthCheck(DatabaseMigrationStatus status) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(status.Applied.IsCompletedSuccessfully
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("Database migrations haven't been applied yet."));
}
