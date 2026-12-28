using System.Net;
using MicroCommerce.ApiService.Features.Inventory.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace MicroCommerce.FunctionalTests;

/// <summary>
/// The API as the local cluster runs it (031): in Production, with the health endpoints and the migrations
/// turned on by name, and several copies starting at once on an empty database.
/// </summary>
public class ClusterStartupTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18-alpine").Build();

    public async ValueTask InitializeAsync() => await _postgres.StartAsync();

    // US2 #3
    [Fact]
    public async Task Copies_starting_together_create_the_schema_once()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var first = Copy(clusterSettings: true);
        await using var second = Copy(clusterSettings: true);
        await using var third = Copy(clusterSettings: true);

        await Task.WhenAll(new[] { first, second, third }.Select(copy => Task.Run(() => HealthyAsync(copy, ct), ct)));

        await using var scope = first.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Database;
        (await database.GetPendingMigrationsAsync(ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Production_keeps_the_health_endpoints_closed_unless_they_are_turned_on()
    {
        await using var copy = Copy(clusterSettings: false);
        using var client = copy.CreateClient();

        (await client.GetAsync("/health", TestContext.Current.CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    public async ValueTask DisposeAsync()
    {
        await _postgres.DisposeAsync();
    }

    private WebApplicationFactory<Program> Copy(bool clusterSettings) => new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
    {
        b.UseEnvironment("Production");
        b.UseSetting("ConnectionStrings:micro-commerce-db", _postgres.GetConnectionString());
        if (clusterSettings)
        {
            b.UseSetting("Database:MigrateOnStartup", "true");
            b.UseSetting("HealthEndpoints:Enabled", "true");
        }
    });

    private static async Task HealthyAsync(WebApplicationFactory<Program> copy, CancellationToken ct)
    {
        using var client = copy.CreateClient();
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while ((await client.GetAsync("/health", ct)).StatusCode != HttpStatusCode.OK)
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("The API didn't become healthy.");
            await Task.Delay(200, ct);
        }
    }
}
