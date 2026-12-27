using FastEndpoints;
using FluentValidation;
using MicroCommerce.ApiService.Features.Buying.Data;
using MicroCommerce.ApiService.Features.Catalog.FlashSales;
using MicroCommerce.ApiService.Infrastructure.Messaging;
using MicroCommerce.Domain.Catalog;
using Microsoft.EntityFrameworkCore;

namespace MicroCommerce.ApiService.Features.Buying;

/// <summary>A Dapr CloudEvent envelope; only its data matters here.</summary>
public sealed record FlashSaleStartedCloudEvent(FlashSaleStartedV1? Data);

public sealed class FlashSaleStartedCloudEventValidator : Validator<FlashSaleStartedCloudEvent>
{
    public FlashSaleStartedCloudEventValidator()
    {
        RuleFor(x => x.Data).NotNull().WithMessage("data is required.");
        When(x => x.Data is not null, () =>
        {
            RuleFor(x => x.Data!.FlashSaleId).NotEmpty().WithMessage("data.flashSaleId is required.");
            RuleFor(x => x.Data!.Offers).NotEmpty().WithMessage("data.offers is required.");
        });
    }
}

/// <summary>
/// Finds the Accounts whose Cart holds a Variant of a Flash Sale that just started, and announces it to each. Only
/// Buying knows Carts, so Catalog can't do it. A repeated delivery announces the same event IDs again, which the
/// receiver ignores.
/// </summary>
public sealed class FlashSaleStartedSubscriber(BuyingDbContext db, IIntegrationEventPublisher publisher, TimeProvider timeProvider)
    : Endpoint<FlashSaleStartedCloudEvent>
{
    public const string Route = "/dapr/events/flash-sale-started";

    public override void Configure()
    {
        Post(Route);
        RoutePrefixOverride(string.Empty);
        AuthSchemes(DaprSubscribeEndpoint.AuthScheme);
        Options(x => x.ExcludeFromDescription());
    }

    public override async Task HandleAsync(FlashSaleStartedCloudEvent req, CancellationToken ct)
    {
        var sale = req.Data!;
        if (timeProvider.GetUtcNow() < sale.EndsAt)
        {
            var names = sale.Offers.ToDictionary(o => VariantId.From(o.VariantId), o => o.ProductName);
            var ids = names.Keys.ToList();
            var carts = await db.Carts.AsNoTracking()
                .Where(c => c.Lines.Any(l => ids.Contains(l.VariantId)))
                .Select(c => new { AccountId = c.Id, Variants = c.Lines.Where(l => ids.Contains(l.VariantId)).Select(l => l.VariantId).ToList() })
                .ToListAsync(ct);

            foreach (var cart in carts)
            {
                await publisher.PublishAsync(CartFlashSaleStartedV1.Topic, new CartFlashSaleStartedV1(
                    CartFlashSaleStartedV1.EventIdFor(sale.FlashSaleId, cart.AccountId), cart.AccountId.Value, sale.FlashSaleId, sale.EndsAt,
                    cart.Variants.Select(v => names[v]).Distinct().ToList()), ct);
            }
        }

        await Send.OkAsync(cancellation: ct);
    }
}
