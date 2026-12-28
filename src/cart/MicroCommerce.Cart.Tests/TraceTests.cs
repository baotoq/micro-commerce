using System.Collections.Concurrent;
using System.Diagnostics;
using Grpc.Core;
using MicroCommerce.Contracts.Catalog.V1;
using MicroCommerce.ServiceDefaults.Calls;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry;
using OpenTelemetry.Trace;

namespace MicroCommerce.Carts.Tests;

/// <summary>What Cart asks other services stays in the trace of the request that needed it (037 SR-006).</summary>
public class TraceTests
{
    [Fact]
    public async Task Each_step_of_a_call_to_another_service_leads_back_to_the_request()
    {
        var sent = new SentSpans();
        var builder = WebApplication.CreateBuilder();
        builder.AddServiceDefaults();
        // Nothing listens there. A call that fails is traced like any other.
        builder.Configuration["Catalog:Address"] = "http://localhost:1";
        builder.Services.AddServiceClient<CatalogService.CatalogServiceClient>("Catalog");
        builder.Services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(sent));
        await using var app = builder.Build();
        app.Services.GetRequiredService<TracerProvider>();

        using var request = new Activity("request") { ActivityTraceFlags = ActivityTraceFlags.Recorded }.Start();
        var call = app.Services.GetRequiredService<CatalogService.CatalogServiceClient>()
            .GetProductsAsync(new(), deadline: DateTime.UtcNow.AddSeconds(1), cancellationToken: TestContext.Current.CancellationToken);
        await Should.ThrowAsync<RpcException>(async () => await call);

        var spans = sent.Where(s => s.TraceId == request.TraceId).ToList();
        spans.ShouldNotBeEmpty();
        spans.Select(s => s.ParentSpanId).ShouldBeSubsetOf([request.SpanId, .. spans.Select(s => s.SpanId)]);
    }

    private sealed class SentSpans : BaseProcessor<Activity>, IEnumerable<Activity>
    {
        private readonly ConcurrentQueue<Activity> _spans = new();

        public override void OnEnd(Activity data) => _spans.Enqueue(data);

        public IEnumerator<Activity> GetEnumerator() => _spans.GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
