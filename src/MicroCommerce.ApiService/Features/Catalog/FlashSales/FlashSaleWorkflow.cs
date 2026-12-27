using MicroCommerce.ApiService.Features.Catalog.Data;
using MicroCommerce.ApiService.Infrastructure.Messaging;
using MicroCommerce.Domain.Catalog;
using Microsoft.EntityFrameworkCore;
using Temporalio.Activities;
using Temporalio.Workflows;

namespace MicroCommerce.ApiService.Features.Catalog.FlashSales;

public sealed record FlashSaleStartedOffer(Guid VariantId, Guid ProductId, string ProductName, long Price);

/// <summary>Integration event: a Flash Sale started (019 contracts/events.md).</summary>
public sealed record FlashSaleStartedV1(string EventId, Guid FlashSaleId, DateTimeOffset EndsAt, IReadOnlyList<FlashSaleStartedOffer> Offers)
{
    public const string Topic = "flash-sale-started";

    public static string EventIdFor(Guid flashSaleId) => $"{Topic}:{flashSaleId}";
}

/// <summary>
/// Waits for a Flash Sale to start, then announces it. The Flash Sale itself runs by the clock alone (022 FR-008):
/// without this workflow only the announcement is missing.
/// </summary>
[Workflow]
public sealed class FlashSaleWorkflow
{
    private static readonly ActivityOptions Activity = new() { StartToCloseTimeout = TimeSpan.FromSeconds(30) };

    public static string WorkflowId(FlashSaleId id) => $"flash-sale-{id.Value}";

    [WorkflowRun]
    public async Task RunAsync(Guid flashSaleId, DateTimeOffset startsAt)
    {
        var wait = startsAt - new DateTimeOffset(Workflow.UtcNow, TimeSpan.Zero);
        if (wait > TimeSpan.Zero) await Workflow.DelayAsync(wait);
        await Workflow.ExecuteActivityAsync((FlashSaleActivities a) => a.AnnounceFlashSaleStartedAsync(flashSaleId), Activity);
    }
}

public sealed class FlashSaleActivities(CatalogDbContext db, IIntegrationEventPublisher publisher, TimeProvider timeProvider)
{
    [Activity]
    public async Task AnnounceFlashSaleStartedAsync(Guid flashSaleId)
    {
        var ct = ActivityExecutionContext.HasCurrent ? ActivityExecutionContext.Current.CancellationToken : default;
        var id = FlashSaleId.From(flashSaleId);
        var sale = await db.FlashSales.AsNoTracking().SingleAsync(s => s.Id == id, ct);
        // Announced too late, for example after a long outage.
        if (sale.StatusAt(timeProvider.GetUtcNow()) == FlashSaleStatus.Ended) return;

        var prices = sale.Offers.ToDictionary(o => o.VariantId, o => o.Price.Value);
        var ids = prices.Keys.ToList();
        // A Product that was unpublished or removed in the meantime isn't on sale.
        var variants = await db.Products.AsNoTracking()
            .Where(p => p.Status == ProductStatus.Published)
            .SelectMany(p => p.Variants, (p, v) => new { VariantId = v.Id, ProductId = p.Id, p.Name })
            .Where(v => ids.Contains(v.VariantId))
            .ToListAsync(ct);
        if (variants.Count == 0) return;

        await publisher.PublishAsync(FlashSaleStartedV1.Topic, new FlashSaleStartedV1(
            FlashSaleStartedV1.EventIdFor(flashSaleId), flashSaleId, sale.EndsAt,
            variants.Select(v => new FlashSaleStartedOffer(v.VariantId.Value, v.ProductId.Value, v.Name, prices[v.VariantId])).ToList()), ct);
    }
}
