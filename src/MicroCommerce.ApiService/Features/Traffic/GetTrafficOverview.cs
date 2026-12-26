using FastEndpoints;
using FluentValidation;
using MicroCommerce.ApiService.Features.Accounts;
using MicroCommerce.ApiService.Features.Catalog;
using MicroCommerce.ApiService.Infrastructure;
using MicroCommerce.Domain.Traffic;

namespace MicroCommerce.ApiService.Features.Traffic;

public sealed record GetTrafficOverviewRequest([property: QueryParam] int? Days);

public sealed record DayViews(DateOnly Date, long Views);

public sealed record ProductTraffic(Guid ProductId, string Name, long Views);

public sealed record KeywordPopularity(string Keyword, long Searches, long ViewsOfYourProducts);

public sealed record TrafficOverviewResponse(
    DateOnly From,
    DateOnly To,
    long TotalViews,
    long PreviousTotalViews,
    IReadOnlyList<DayViews> ViewsByDay,
    IReadOnlyList<ProductTraffic> TopProducts,
    IReadOnlyList<KeywordPopularity> TopKeywords);

public sealed class GetTrafficOverviewValidator : Validator<GetTrafficOverviewRequest>
{
    public GetTrafficOverviewValidator()
    {
        RuleFor(x => x.Days)
            .Must(d => d is null || TrafficPeriod.AllowedDays.Contains(d.Value))
            .WithMessage($"days must be one of {string.Join(", ", TrafficPeriod.AllowedDays)}.");
    }
}

/// <summary>Views of the signed-in Merchant's Products, and what Buyers search for (FR-005 to FR-008).</summary>
public sealed class GetTrafficOverviewEndpoint(
    TrafficReport report, IProductDirectory products, ICurrentMerchant currentMerchant, TimeProvider clock, ILogger<GetTrafficOverviewEndpoint> logger)
    : Endpoint<GetTrafficOverviewRequest, TrafficOverviewResponse>
{
    public const int DefaultDays = 30;

    public override void Configure()
    {
        Get("/traffic");
        Group<MerchantCentreGroup>();
        Summary(s =>
        {
            s.Summary = "The signed-in Merchant's Traffic Overview for the last 7, 30 or 90 days";
            s.Responses[400] = "days is not 7, 30 or 90.";
            s.Responses[401] = "Not signed in.";
            s.Responses[403] = "merchant-required: the Account owns no Merchant.";
            s.Responses[503] = "traffic-unavailable: the figures can't be read now.";
        });
    }

    public override async Task HandleAsync(GetTrafficOverviewRequest req, CancellationToken ct)
    {
        var period = TrafficPeriod.LastDays(req.Days ?? DefaultDays, clock.GetUtcNow());

        TrafficFigures figures;
        try
        {
            figures = await report.ReadAsync(currentMerchant.Id, period, ct);
        }
        catch (TrafficUnavailableException e)
        {
            logger.LogWarning(e, "The Traffic Overview is unavailable");
            await Send.ResultAsync(Problems.TrafficUnavailableResult());
            return;
        }

        var names = await products.GetNamesAsync(figures.TopProducts.Select(p => p.ProductId).ToList(), ct);
        var viewsByDay = period.EachDay().Select(d => new DayViews(d, figures.ViewsByDay.GetValueOrDefault(d))).ToList();

        await Send.OkAsync(new TrafficOverviewResponse(
            period.From,
            period.To,
            viewsByDay.Sum(d => d.Views),
            period.Previous.EachDay().Sum(d => figures.ViewsByDay.GetValueOrDefault(d)),
            viewsByDay,
            figures.TopProducts
                .Where(p => names.ContainsKey(p.ProductId))
                .Select(p => new ProductTraffic(p.ProductId.Value, names[p.ProductId], p.Views))
                .ToList(),
            figures.TopKeywords.Select(k => new KeywordPopularity(k.Keyword, k.Searches, k.Views)).ToList()), ct);
    }
}
