using FastEndpoints;
using MicroCommerce.ApiService.Features.Buying.Data;
using MicroCommerce.ApiService.Features.Catalog;
using MicroCommerce.ApiService.Features.Catalog.Moderation;
using Microsoft.EntityFrameworkCore;

namespace MicroCommerce.ApiService.Features.Buying.Payments;

public sealed record OperatorRefundResponse(
    Guid Id, Guid CheckoutId, Guid AttemptId, long Amount, long CheckoutTotal, string Cause, DateTimeOffset RequestedAt, DateTimeOffset? CompletedAt);

/// <summary>Every Refund, for Platform Operators, who must see money of a wrong amount (009, edge cases). It names no Buyer.</summary>
public sealed class ListRefundsEndpoint(BuyingDbContext db) : Endpoint<ListCheckoutsRequest, PagedResponse<OperatorRefundResponse>>
{
    public override void Configure()
    {
        Get("/refunds");
        Group<OpsGroup>();
        Summary(s =>
        {
            s.Summary = "Every Refund, newest first";
            s.Responses[400] = "page or pageSize below 1.";
        });
    }

    public override async Task HandleAsync(ListCheckoutsRequest req, CancellationToken ct)
    {
        var (page, pageSize) = Paging.Normalize(req.Page, req.PageSize);
        var refunds = db.Checkouts.AsNoTracking().SelectMany(c => c.Refunds, (c, r) => new { CheckoutId = c.Id, c.Total, Refund = r });
        var total = await refunds.CountAsync(ct);
        var items = await refunds
            .OrderByDescending(x => x.Refund.RequestedAt).ThenByDescending(x => x.Refund.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync(ct);

        await Send.OkAsync(new PagedResponse<OperatorRefundResponse>(
            items.Select(x => new OperatorRefundResponse(
                x.Refund.Id.Value, x.CheckoutId.Value, x.Refund.AttemptId.Value, x.Refund.Amount.Value, x.Total.Value,
                x.Refund.Cause.ToString(), x.Refund.RequestedAt, x.Refund.CompletedAt)).ToList(),
            page, pageSize, total), ct);
    }
}
