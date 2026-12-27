using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using MicroCommerce.ApiService.Features.Buying;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Metrics;
using Temporalio.Client;

namespace MicroCommerce.FunctionalTests.Features.Telemetry;

/// <summary>What the API reports about itself (035).</summary>
public class TelemetryTests(ApiFixture app) : TestBase<ApiFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // US1 #1
    [Fact]
    public async Task A_checkouts_trace_goes_from_the_request_through_its_workflow()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync();
        var buyer = app.ClientFor(TestActor.Buyer());
        await buyer.AddedToCartAsync(product.Variants[0].Id);

        var trace = Join(buyer);
        var checkout = await buyer.PlacedAsync();
        await ExpireAsync(checkout.Id);

        await SpansAsync(trace, "StartWorkflow:CheckoutWorkflow", "RunWorkflow:CheckoutWorkflow", "RunActivity:ExpireCheckout", "RunActivity:ReleaseReservations");
    }

    // US3
    [Fact]
    public async Task Reading_the_traffic_overview_traces_clickhouse_without_its_sql_or_password()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var trace = Join(merchant);

        (await merchant.GetAsync("/api/merchant/traffic", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var spans = app.Spans.InTrace(trace).Where(s => s.Source.Name == "ClickHouse.Driver").ToList();
        spans.ShouldNotBeEmpty();
        spans.SelectMany(s => s.TagObjects).ShouldAllBe(t => t.Key != "db.statement" && !$"{t.Value}".Contains(ApiFixture.ClickHousePassword));
    }

    // US4. Other tests place Checkouts at the same time, so the totals can only be compared with "at least".
    [Fact]
    public async Task The_marketplaces_own_figures_are_exported()
    {
        const string placed = "marketplace.checkouts{status=AwaitingPayment}";
        const string expired = "marketplace.checkouts{status=Expired}";
        const string started = "marketplace.payment_attempts{status=InProgress}";
        var meters = app.Services.GetRequiredService<MeterProvider>();
        meters.ForceFlush();
        var before = (Placed: app.Counters[placed], Expired: app.Counters[expired], Started: app.Counters[started]);
        var (merchant, _, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync();
        var buyer = app.ClientFor(TestActor.Buyer());
        await buyer.AddedToCartAsync(product.Variants[0].Id);

        var checkout = await buyer.PlacedAsync();
        (await buyer.PostAsync($"/api/checkouts/{checkout.Id}/payment-attempts", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.Created);
        await ExpireAsync(checkout.Id);
        meters.ForceFlush();

        app.Counters[placed].ShouldBeGreaterThan(before.Placed);
        app.Counters[expired].ShouldBeGreaterThan(before.Expired);
        app.Counters[started].ShouldBeGreaterThan(before.Started);
    }

    /// <summary>Makes the client's requests part of one new trace, as the browser does.</summary>
    private static ActivityTraceId Join(HttpClient client)
    {
        var id = ActivityTraceId.CreateRandom();
        client.DefaultRequestHeaders.Add("traceparent", $"00-{id}-{ActivitySpanId.CreateRandom()}-01");
        return id;
    }

    /// <summary>Waits for the spans: a workflow's result arrives a moment before its last span ends.</summary>
    private async Task SpansAsync(ActivityTraceId trace, params string[] names)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (true)
        {
            var seen = app.Spans.InTrace(trace).Select(s => s.DisplayName).ToList();
            if (names.All(seen.Contains)) return;
            DateTime.UtcNow.ShouldBeLessThan(deadline, $"Only these spans were in the trace: {string.Join(", ", seen)}");
            await Task.Delay(100, Ct);
        }
    }

    private async Task ExpireAsync(Guid checkoutId)
    {
        var handle = app.Services.GetRequiredService<ITemporalClient>()
            .GetWorkflowHandle<CheckoutWorkflow>(CheckoutWorkflow.WorkflowId(CheckoutId.From(checkoutId)));
        await handle.SignalAsync(wf => wf.PaymentWindowElapsedAsync());
        await handle.GetResultAsync().WaitAsync(TimeSpan.FromSeconds(30), Ct);
    }
}
