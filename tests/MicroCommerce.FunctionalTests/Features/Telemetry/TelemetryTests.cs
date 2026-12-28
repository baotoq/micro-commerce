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
    public async Task An_orders_trace_goes_from_the_request_through_its_workflow()
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync();
        var buyer = app.ClientFor(TestActor.Buyer());
        await buyer.AddedToCartAsync(product.Id);

        var trace = Join(buyer);
        var order = await buyer.PlacedAsync();
        await ExpireAsync(order.Id);

        await SpansAsync(trace, "StartWorkflow:OrderWorkflow", "RunWorkflow:OrderWorkflow", "RunActivity:CancelOrder", "RunActivity:ReleaseReservations");
    }

    // US4. Other tests place Orders at the same time, so the totals can only be compared with "at least".
    [Fact]
    public async Task The_shops_own_figures_are_exported()
    {
        const string placed = "shop.orders{status=AwaitingPayment}";
        const string cancelled = "shop.orders{status=Cancelled}";
        const string started = "shop.payment_attempts{status=InProgress}";
        var meters = app.Services.GetRequiredService<MeterProvider>();
        meters.ForceFlush();
        var before = (Placed: app.Counters[placed], Cancelled: app.Counters[cancelled], Started: app.Counters[started]);
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync();
        var buyer = app.ClientFor(TestActor.Buyer());
        await buyer.AddedToCartAsync(product.Id);

        var order = await buyer.PlacedAsync();
        (await buyer.PostAsync($"/api/orders/{order.Id}/payment-attempts", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.Created);
        await ExpireAsync(order.Id);
        meters.ForceFlush();

        app.Counters[placed].ShouldBeGreaterThan(before.Placed);
        app.Counters[cancelled].ShouldBeGreaterThan(before.Cancelled);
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

    private async Task ExpireAsync(Guid orderId)
    {
        var handle = app.Services.GetRequiredService<ITemporalClient>()
            .GetWorkflowHandle<OrderWorkflow>(OrderWorkflow.WorkflowId(OrderId.From(orderId)));
        await handle.SignalAsync(wf => wf.PaymentWindowElapsedAsync());
        await handle.GetResultAsync().WaitAsync(TimeSpan.FromSeconds(30), Ct);
    }
}
