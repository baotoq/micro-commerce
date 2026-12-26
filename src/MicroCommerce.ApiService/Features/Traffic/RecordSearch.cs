using FastEndpoints;
using FluentValidation;
using MicroCommerce.ApiService.Features.Catalog.Marketplace;
using MicroCommerce.ApiService.Features.Traffic.Data;
using MicroCommerce.Domain.Traffic;

namespace MicroCommerce.ApiService.Features.Traffic;

public sealed record RecordSearchRequest(string? Query);

public sealed class RecordSearchValidator : Validator<RecordSearchRequest>
{
    public RecordSearchValidator()
    {
        RuleFor(x => x.Query)
            .Must(q => SearchKeyword.TryFrom(q!, out _))
            .WithMessage($"query must be 1 to {SearchKeyword.MaxLength} characters.");
    }
}

/// <summary>Counts one submitted search (FR-002).</summary>
public sealed class RecordSearchEndpoint(TrafficDbContext db, TimeProvider clock) : Endpoint<RecordSearchRequest>
{
    public override void Configure()
    {
        Post("/searches");
        Group<MarketplaceGroup>();
        Summary(s =>
        {
            s.Summary = "Count a submitted search";
            s.Responses[204] = "Counted.";
            s.Responses[400] = "query is blank or over 200 characters.";
        });
    }

    public override async Task HandleAsync(RecordSearchRequest req, CancellationToken ct)
    {
        db.ProductSearches.Add(ProductSearch.Record(SearchKeyword.From(req.Query!), clock.GetUtcNow()));
        await db.SaveChangesAsync(ct);
        await Send.NoContentAsync(ct);
    }
}
