using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using FastEndpoints;
using MicroCommerce.ApiService.Features.Catalog.Data;
using MicroCommerce.ApiService.Features.Catalog.Marketplace;
using MicroCommerce.ApiService.Features.Catalog.MerchantProducts;
using MicroCommerce.Domain.Catalog;
using Microsoft.EntityFrameworkCore;

namespace MicroCommerce.ApiService.Features.Catalog.FlashSales;

/// <summary>What each Variant costs now and how many are left. ServerTime lets a countdown ignore a wrong clock.</summary>
public sealed record LiveOffersEvent(DateTimeOffset ServerTime, IReadOnlyList<MarketplaceVariant> Variants);

/// <summary>
/// Tells everyone looking at a Product when its prices or quantities change. All viewers of a Product
/// share one reader, so a crowd costs this process one small query a second. Reading instead of being
/// told means that the clock starts and ends Flash Sales and that any number of instances agree.
/// </summary>
public sealed class LiveOffers(IServiceScopeFactory scopes, TimeProvider timeProvider, IHostApplicationLifetime lifetime, ILogger<LiveOffers> logger)
{
    private static readonly TimeSpan ReadEvery = TimeSpan.FromSeconds(1);

    // Also sent unchanged, so a proxy doesn't close a quiet connection.
    private static readonly TimeSpan RepeatAfter = TimeSpan.FromSeconds(15);

    private readonly Lock _lock = new();
    private readonly Dictionary<ProductId, Feed> _feeds = [];

    private sealed class Feed
    {
        public readonly HashSet<Channel<LiveOffersEvent>> Viewers = [];
        public LiveOffersEvent? Latest;
    }

    /// <summary>The offers now and after every change. Ends when Buyers can't see the Product any more.</summary>
    public async IAsyncEnumerable<LiveOffersEvent> WatchAsync(ProductId id, [EnumeratorCancellation] CancellationToken ct)
    {
        // Only the newest matters: a slow viewer skips what it missed.
        var viewer = Channel.CreateBounded<LiveOffersEvent>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest });
        lock (_lock)
        {
            if (!_feeds.TryGetValue(id, out var feed))
            {
                _feeds[id] = feed = new Feed();
                _ = Task.Run(() => ReadAsync(id, feed), CancellationToken.None);
            }

            feed.Viewers.Add(viewer);
            if (feed.Latest is { } latest) viewer.Writer.TryWrite(latest with { ServerTime = timeProvider.GetUtcNow() });
        }

        try
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct, lifetime.ApplicationStopping);
            while (await MoreAsync(viewer.Reader, stop.Token))
            {
                while (viewer.Reader.TryRead(out var offers)) yield return offers;
            }
        }
        finally
        {
            lock (_lock)
            {
                if (_feeds.TryGetValue(id, out var feed)) feed.Viewers.Remove(viewer);
            }
        }
    }

    /// <summary>False at the end, and also when the viewer left or the process is stopping.</summary>
    private static async Task<bool> MoreAsync(ChannelReader<LiveOffersEvent> reader, CancellationToken ct)
    {
        try
        {
            return await reader.WaitToReadAsync(ct);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>Runs while the Product has viewers.</summary>
    private async Task ReadAsync(ProductId id, Feed feed)
    {
        using var timer = new PeriodicTimer(ReadEvery, timeProvider);
        string? sent = null;
        DateTimeOffset sentAt = default;
        do
        {
            IReadOnlyList<MarketplaceVariant>? variants;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
                var product = await db.Products.AsNoTracking().VisibleToBuyers().SingleOrDefaultAsync(p => p.Id == id, lifetime.ApplicationStopping);
                variants = product is null ? null : await db.MarketplaceVariantsAsync(product, timeProvider.GetUtcNow(), lifetime.ApplicationStopping);
            }
            catch (OperationCanceledException) when (lifetime.ApplicationStopping.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                logger.LogWarning(e, "Reading the live offers of Product {ProductId} failed; trying again", id);
                continue;
            }

            var now = timeProvider.GetUtcNow();
            var json = JsonSerializer.Serialize(variants);
            lock (_lock)
            {
                if (variants is null)
                {
                    foreach (var viewer in feed.Viewers) viewer.Writer.TryComplete();
                    _feeds.Remove(id);
                    return;
                }

                if (json == sent && now - sentAt < RepeatAfter) continue;
                (sent, sentAt) = (json, now);
                feed.Latest = new LiveOffersEvent(now, variants);
                foreach (var viewer in feed.Viewers) viewer.Writer.TryWrite(feed.Latest);
            }
        }
        while (await timer.WaitForNextTickAsync() && HasViewers(id, feed));
    }

    /// <summary>Forgets the feed when nobody is left. Under the lock, so a new viewer never joins a dead one.</summary>
    private bool HasViewers(ProductId id, Feed feed)
    {
        lock (_lock)
        {
            if (feed.Viewers.Count > 0) return true;
            _feeds.Remove(id);
            return false;
        }
    }
}

/// <summary>A Product's prices and quantities as server-sent events, one <c>offers</c> event per change.</summary>
public sealed class LiveOffersEndpoint(LiveOffers live, CatalogDbContext db) : Endpoint<ProductIdRequest>
{
    public override void Configure()
    {
        Get("/products/{id}/live");
        Group<MarketplaceGroup>();
        Summary(s =>
        {
            s.Summary = "A Published Product's prices and quantities, live (text/event-stream)";
            s.Responses[404] = "No such Product, or it isn't Published.";
        });
    }

    public override async Task HandleAsync(ProductIdRequest req, CancellationToken ct)
    {
        var id = ProductId.From(req.Id);
        if (!await db.Products.VisibleToBuyers().AnyAsync(p => p.Id == id, ct))
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        await Send.EventStreamAsync("offers", live.WatchAsync(id, ct), ct);
    }
}
