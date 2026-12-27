using FastEndpoints;
using FluentValidation;
using MicroCommerce.ApiService.Features.Accounts;
using MicroCommerce.ApiService.Features.Catalog;
using MicroCommerce.ApiService.Features.Catalog.Marketplace;
using MicroCommerce.ApiService.Features.Traffic.Data;
using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.Traffic;

namespace MicroCommerce.ApiService.Features.Traffic;

public sealed record RecordProductViewRequest(Guid Id, string? SearchQuery);

public sealed class RecordProductViewValidator : Validator<RecordProductViewRequest>
{
    public RecordProductViewValidator()
    {
        RuleFor(x => x.SearchQuery)
            .Must(q => SearchKeyword.TryFrom(q!, out _))
            .When(x => x.SearchQuery is not null)
            .WithMessage($"searchQuery must be 1 to {SearchKeyword.MaxLength} characters.");
    }
}

/// <summary>Counts one opening of a Published Product's page (FR-001, FR-004).</summary>
public sealed class RecordProductViewEndpoint(
    TrafficDbContext db, IProductDirectory products, ICurrentAccount currentAccount, IMerchantDirectory merchants, TimeProvider clock)
    : Endpoint<RecordProductViewRequest>
{
    public override void Configure()
    {
        Post("/products/{id}/views");
        Group<MarketplaceGroup>();
        Summary(s =>
        {
            s.Summary = "Count a view of a Published Product";
            s.Responses[204] = "Counted, unless the signed-in Account owns the Product's Merchant.";
            s.Responses[400] = "searchQuery is blank or over 200 characters.";
            s.Responses[404] = "No such Product, or it isn't Published.";
        });
    }

    public override async Task HandleAsync(RecordProductViewRequest req, CancellationToken ct)
    {
        var productId = ProductId.From(req.Id);
        if (await products.FindMerchantOfVisibleAsync(productId, ct) is not { } merchantId)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        var own = currentAccount.TryGet(out var account) ? await merchants.FindByAccountAsync(account.Id, ct) : null;
        SearchKeyword? keyword = req.SearchQuery is { } query ? SearchKeyword.From(query) : null;
        if (ProductView.Record(productId, merchantId, own?.Id, keyword, clock.GetUtcNow()) is { } view)
        {
            db.ProductViews.Add(view);
            await db.SaveChangesAsync(ct);
        }

        await Send.NoContentAsync(ct);
    }
}
