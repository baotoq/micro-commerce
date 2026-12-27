using FastEndpoints;
using FluentValidation;
using MicroCommerce.ApiService.Features.Accounts;
using MicroCommerce.ApiService.Features.Catalog.MerchantProducts;
using MicroCommerce.ApiService.Infrastructure;
using MicroCommerce.Domain.Catalog;
using Microsoft.EntityFrameworkCore;

namespace MicroCommerce.ApiService.Features.Catalog.FlashSales;

public sealed record FlashSaleOfferRequest(Guid VariantId, long? Price, int? Units);

public sealed record ScheduleFlashSaleRequest(
    DateTimeOffset? StartsAt, DateTimeOffset? EndsAt, int? LimitPerAccount, List<FlashSaleOfferRequest> Offers);

public sealed class ScheduleFlashSaleValidator : Validator<ScheduleFlashSaleRequest>
{
    public ScheduleFlashSaleValidator()
    {
        var days = FlashSale.MaxDuration.Days;
        RuleFor(x => x.StartsAt).NotNull().WithMessage("startsAt is required.");
        RuleFor(x => x.EndsAt).NotNull().WithMessage("endsAt is required.");
        RuleFor(x => x.EndsAt).Must((x, end) => end > x.StartsAt && end - x.StartsAt <= FlashSale.MaxDuration)
            .When(x => x.StartsAt is not null && x.EndsAt is not null)
            .WithMessage($"endsAt must be after startsAt, by at most {days} days.");
        RuleFor(x => x.LimitPerAccount).GreaterThan(0).WithMessage("limitPerAccount must be above 0.");
        RuleFor(x => x.Offers).Must(o => o?.Count is > 0 and <= FlashSale.MaxOffers).WithMessage($"offers must list 1 to {FlashSale.MaxOffers} Variants.");
        RuleFor(x => x.Offers).Must(o => o.DistinctBy(x => x?.VariantId).Count() == o.Count)
            .When(x => x.Offers is not null).WithMessage("offers must list each Variant once.");
        RuleForEach(x => x.Offers).NotNull().WithMessage("offers must not contain null.").ChildRules(offer =>
        {
            offer.RuleFor(o => o.Price).NotNull().InclusiveBetween(1, Money.MaxValue).WithMessage("price must be above 0.");
            offer.RuleFor(o => o.Units).NotNull().InclusiveBetween(1, FlashSale.MaxUnits).WithMessage($"units must be 1 to {FlashSale.MaxUnits}.");
        });
    }
}

/// <summary>One Variant in a Flash Sale. The Product is null once the Merchant edited the Variant away.</summary>
public sealed record FlashSaleOfferResponse(
    Guid VariantId, Guid? ProductId, string? ProductName, IReadOnlyList<string> OptionValues, long Price, int Units, int Sold);

public sealed record FlashSaleResponse(
    Guid Id, string Status, DateTimeOffset StartsAt, DateTimeOffset EndsAt, int? LimitPerAccount, IReadOnlyList<FlashSaleOfferResponse> Offers);

/// <summary>A Merchant schedules a Flash Sale for Variants of its Published Products (022 FR-008, FR-009).</summary>
public sealed class ScheduleFlashSaleEndpoint(
    MerchantCatalog catalog, ICurrentMerchant currentMerchant, CatalogWorkflows workflows, TimeProvider timeProvider,
    ILogger<ScheduleFlashSaleEndpoint> logger)
    : Endpoint<ScheduleFlashSaleRequest, FlashSaleResponse>
{
    public override void Configure()
    {
        Post("/flash-sales");
        Group<MerchantCentreGroup>();
        Summary(s =>
        {
            s.Summary = "Schedule a Flash Sale";
            s.Responses[400] = "A field is invalid, or a Variant isn't one of the Merchant's Published Products'.";
            s.Responses[401] = "Not signed in.";
            s.Responses[403] = "merchant-required: the Account owns no Merchant.";
            s.Responses[409] = "flash-sale-overlap: a Variant is in another Flash Sale at that time.";
            s.Responses[422] = "A price isn't below the normal one, or the Flash Sale is already over.";
        });
    }

    public override async Task HandleAsync(ScheduleFlashSaleRequest req, CancellationToken ct)
    {
        var db = catalog.Db;
        var (startsAt, endsAt) = (req.StartsAt!.Value.ToUniversalTime(), req.EndsAt!.Value.ToUniversalTime());
        var ids = req.Offers.Select(o => VariantId.From(o.VariantId)).ToList();

        // Neither when a Variant isn't the Merchant's to sell.
        var (sale, overlaps) = await db.Database.CreateExecutionStrategy().ExecuteAsync(async Task<(FlashSale? Sale, bool Overlaps)> () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);

            // One at a time per Variant, so two overlapping Flash Sales can't both pass the check below.
            await db.LockVariantsAsync(ids, ct);
            var prices = await catalog.Products.AsNoTracking()
                .Where(p => p.Status == ProductStatus.Published)
                .SelectMany(p => p.Variants)
                .Where(v => ids.Contains(v.Id))
                .ToDictionaryAsync(v => v.Id, v => v.Price, ct);
            if (prices.Count != ids.Count) return (null, false);

            if (await db.FlashSales.Where(FlashSale.Overlapping(startsAt, endsAt)).AnyAsync(s => s.Offers.Any(o => ids.Contains(o.VariantId)), ct))
                return (null, true);

            var scheduled = FlashSale.Schedule(
                FlashSaleId.New(), currentMerchant.Id, startsAt, endsAt, req.LimitPerAccount,
                req.Offers.Select(o => new FlashSaleOfferSpec(
                    VariantId.From(o.VariantId), prices[VariantId.From(o.VariantId)], Money.From(o.Price!.Value), o.Units!.Value)).ToList(),
                timeProvider.GetUtcNow());
            db.FlashSales.Add(scheduled);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return (scheduled, false);
        });

        if (overlaps)
        {
            await Send.ResultAsync(Problems.Conflict(Problems.FlashSaleOverlap));
            return;
        }

        if (sale is null)
        {
            AddError(r => r.Offers, "offers must be Variants of your own Published Products.");
            await Send.ErrorsAsync(cancellation: ct);
            return;
        }

        logger.LogInformation("Flash Sale {FlashSaleId} scheduled by Merchant {MerchantId}", sale.Id, currentMerchant.Id);
        await workflows.TryStartAsync((FlashSaleWorkflow wf) => wf.RunAsync(sale.Id.Value, sale.StartsAt), FlashSaleWorkflow.WorkflowId(sale.Id));
        await Send.ResponseAsync((await catalog.ToResponsesAsync([sale], timeProvider.GetUtcNow(), ct)).Single(), StatusCodes.Status201Created, ct);
    }
}

public sealed record ListFlashSalesRequest(int? Page, int? PageSize);

public sealed class ListFlashSalesValidator : Validator<ListFlashSalesRequest>
{
    public ListFlashSalesValidator()
    {
        RuleFor(x => x.Page).GreaterThanOrEqualTo(1).WithMessage("page must be 1 or more.");
        RuleFor(x => x.PageSize).GreaterThanOrEqualTo(1).WithMessage("pageSize must be 1 or more.");
    }
}

/// <summary>The Merchant's own Flash Sales, the latest to start first (022 FR-014).</summary>
public sealed class ListFlashSalesEndpoint(MerchantCatalog catalog, ICurrentMerchant currentMerchant, TimeProvider timeProvider)
    : Endpoint<ListFlashSalesRequest, PagedResponse<FlashSaleResponse>>
{
    public override void Configure()
    {
        Get("/flash-sales");
        Group<MerchantCentreGroup>();
        Summary(s =>
        {
            s.Summary = "The Merchant's own Flash Sales";
            s.Responses[401] = "Not signed in.";
            s.Responses[403] = "merchant-required: the Account owns no Merchant.";
        });
    }

    public override async Task HandleAsync(ListFlashSalesRequest req, CancellationToken ct)
    {
        var (page, pageSize) = Paging.Normalize(req.Page, req.PageSize);
        var own = catalog.Db.FlashSales.AsNoTracking().Where(s => s.MerchantId == currentMerchant.Id);
        var total = await own.CountAsync(ct);
        var sales = await own.OrderByDescending(s => s.StartsAt).ThenByDescending(s => s.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);

        await Send.OkAsync(new PagedResponse<FlashSaleResponse>(
            await catalog.ToResponsesAsync(sales, timeProvider.GetUtcNow(), ct), page, pageSize, total), ct);
    }
}

internal static class FlashSaleResponses
{
    public static async Task<IReadOnlyList<FlashSaleResponse>> ToResponsesAsync(
        this MerchantCatalog catalog, IReadOnlyList<FlashSale> sales, DateTimeOffset now, CancellationToken ct)
    {
        var saleIds = sales.Select(s => (FlashSaleId?)s.Id).ToList();
        var variantIds = sales.SelectMany(s => s.Offers).Select(o => o.VariantId).Distinct().ToList();
        var variants = await catalog.Products.AsNoTracking()
            .SelectMany(p => p.Variants, (p, v) => new { ProductId = p.Id, p.Name, VariantId = v.Id, v.OptionValues })
            .Where(x => variantIds.Contains(x.VariantId))
            .ToDictionaryAsync(x => x.VariantId, ct);
        var sold = await catalog.Db.Reservations.AsNoTracking()
            .Where(Reservation.SoldAt(now))
            .Where(r => saleIds.Contains(r.FlashSaleId))
            .GroupBy(r => new { r.FlashSaleId, r.VariantId })
            .Select(g => new { g.Key.FlashSaleId, g.Key.VariantId, Quantity = g.Sum(r => r.Quantity) })
            .ToDictionaryAsync(x => (x.FlashSaleId!.Value, x.VariantId), x => x.Quantity, ct);

        return sales.Select(s => new FlashSaleResponse(
            s.Id.Value, s.StatusAt(now).ToString(), s.StartsAt, s.EndsAt, s.LimitPerAccount,
            s.Offers.Select(o =>
            {
                var variant = variants.GetValueOrDefault(o.VariantId);
                return new FlashSaleOfferResponse(
                    o.VariantId.Value, variant?.ProductId.Value, variant?.Name, variant?.OptionValues ?? [], o.Price.Value, o.Units,
                    sold.GetValueOrDefault((s.Id, o.VariantId)));
            }).ToList())).ToList();
    }
}
