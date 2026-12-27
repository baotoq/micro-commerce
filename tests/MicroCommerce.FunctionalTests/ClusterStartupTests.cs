using System.Diagnostics.Metrics;
using System.Net;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using MicroCommerce.ApiService.Features.Buying.Payments;
using MicroCommerce.ApiService.Features.Catalog.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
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
    private readonly IContainer _temporal = new ContainerBuilder("temporalio/temporal:1.11.0")
        .WithCommand(["server", "start-dev", "--ip", "0.0.0.0"])
        .WithPortBinding(7233, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilExternalTcpPortIsAvailable(7233))
        .Build();

    public async ValueTask InitializeAsync() => await Task.WhenAll(_postgres.StartAsync(), _temporal.StartAsync());

    // US2 #3
    [Fact]
    public async Task Copies_starting_together_create_the_schema_and_the_category_tree_once()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var first = Copy(clusterSettings: true);
        await using var second = Copy(clusterSettings: true);
        await using var third = Copy(clusterSettings: true);

        await Task.WhenAll(new[] { first, second, third }.Select(copy => Task.Run(() => HealthyAsync(copy, ct), ct)));

        await using var scope = first.Services.CreateAsyncScope();
        var categories = await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Categories.ToListAsync(ct);
        categories.Count(c => c.ParentId is null).ShouldBe(3);
        categories.Count.ShouldBe(13);
    }

    [Fact]
    public async Task Production_keeps_the_health_endpoints_closed_unless_they_are_turned_on()
    {
        await using var copy = Copy(clusterSettings: false);
        using var client = copy.CreateClient();

        (await client.GetAsync("/health", TestContext.Current.CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // 009 FR-013: a payment that moves no money must not be on offer where money is real.
    [Fact]
    public async Task Production_has_no_simulated_payment_provider()
    {
        await using var copy = Copy(clusterSettings: false);
        using var client = copy.CreateClient();

        (await client.GetAsync($"/api/simulated-provider/payments/{Guid.NewGuid()}", TestContext.Current.CancellationToken))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
        await using var scope = copy.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IPaymentProvider>().ShouldBeOfType<NoPaymentProvider>();
    }

    public async ValueTask DisposeAsync()
    {
        await _postgres.DisposeAsync();
        await _temporal.DisposeAsync();
    }

    // No ClickHouse, as in the cluster: the copies must become healthy without it (030 FR-009).
    private WebApplicationFactory<Program> Copy(bool clusterSettings) => new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
    {
        b.UseEnvironment("Production");
        b.ConfigureTestServices(s => s.AddSingleton<IMeterFactory, OwnMeters>());
        b.UseSetting("ConnectionStrings:micro-commerce-db", _postgres.GetConnectionString());
        b.UseSetting("ConnectionStrings:blobs", "UseDevelopmentStorage=true");
        b.UseSetting("Aspire:Azure:Storage:Blobs:DisableHealthChecks", "true");
        b.UseSetting("Temporal:Address", $"127.0.0.1:{_temporal.GetMappedPublicPort(7233)}");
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
