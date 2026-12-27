using MicroCommerce.ApiService.Features.Accounts;
using MicroCommerce.ApiService.Features.Catalog.Data;
using MicroCommerce.ApiService.Infrastructure.Messaging;
using MicroCommerce.Domain.Catalog;
using Microsoft.EntityFrameworkCore;
using Temporalio.Activities;
using Temporalio.Workflows;

namespace MicroCommerce.ApiService.Features.Catalog.Moderation;

/// <summary>Integration event: a Platform Operator removed a Product of this Account's Merchant (019 contracts/events.md).</summary>
public sealed record ProductRemovedV1(string EventId, Guid AccountId, Guid ProductId, string ProductName)
{
    public const string Topic = "product-removed";

    public static string EventIdFor(Guid productId) => $"{Topic}:{productId}";
}

/// <summary>Announces a removal until the message broker takes it, so the removal itself never waits for it.</summary>
[Workflow]
public sealed class ProductRemovedWorkflow
{
    private static readonly ActivityOptions Activity = new() { StartToCloseTimeout = TimeSpan.FromSeconds(30) };

    public static string WorkflowId(ProductId id) => $"product-removed-{id.Value}";

    [WorkflowRun]
    public Task RunAsync(Guid productId) =>
        Workflow.ExecuteActivityAsync((ProductRemovedActivities a) => a.AnnounceProductRemovedAsync(productId), Activity);
}

public sealed class ProductRemovedActivities(CatalogDbContext db, IMerchantDirectory merchants, IIntegrationEventPublisher publisher)
{
    [Activity]
    public async Task AnnounceProductRemovedAsync(Guid productId)
    {
        var ct = ActivityExecutionContext.HasCurrent ? ActivityExecutionContext.Current.CancellationToken : default;
        var id = ProductId.From(productId);
        var product = await db.Products.AsNoTracking().Where(p => p.Id == id).Select(p => new { p.MerchantId, p.Name }).SingleAsync(ct);
        if (await merchants.FindOwnerAsync(product.MerchantId, ct) is not { } owner) return;

        await publisher.PublishAsync(ProductRemovedV1.Topic,
            new ProductRemovedV1(ProductRemovedV1.EventIdFor(productId), owner.Value, productId, product.Name), ct);
    }
}
