using FastEndpoints;
using MicroCommerce.ApiService.Features.Accounts;
using MicroCommerce.ApiService.Features.Buying.Data;
using MicroCommerce.ApiService.Features.Catalog;
using Microsoft.EntityFrameworkCore;

namespace MicroCommerce.ApiService.Features.Buying.Payments;

public sealed record AdminRefundResponse(
    Guid Id, Guid OrderId, Guid AttemptId, long Amount, long OrderTotal, string Cause, DateTimeOffset RequestedAt, DateTimeOffset? CompletedAt);

/// <summary>Every Refund, for Admins, who must see money of a wrong amount. It names no Buyer.</summary>
public sealed class ListRefundsEndpoint(BuyingDbContext db) : Endpoint<ListOrdersRequest, PagedResponse<AdminRefundResponse>>
{
    public override void Configure()
    {
        Get("/refunds");
        Group<AdminGroup>();
        Summary(s =>
        {
            s.Summary = "Every Refund, newest first";
            s.Responses[400] = "page or pageSize below 1.";
        });
    }

    public override async Task HandleAsync(ListOrdersRequest req, CancellationToken ct)
    {
        var (page, pageSize) = Paging.Normalize(req.Page, req.PageSize);
        var refunds = db.Orders.AsNoTracking().SelectMany(o => o.Refunds, (o, r) => new { OrderId = o.Id, o.Total, Refund = r });
        var total = await refunds.CountAsync(ct);
        var items = await refunds
            .OrderByDescending(x => x.Refund.RequestedAt).ThenByDescending(x => x.Refund.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync(ct);

        await Send.OkAsync(new PagedResponse<AdminRefundResponse>(
            items.Select(x => new AdminRefundResponse(
                x.Refund.Id.Value, x.OrderId.Value, x.Refund.AttemptId.Value, x.Refund.Amount.Value, x.Total.Value,
                x.Refund.Cause.ToString(), x.Refund.RequestedAt, x.Refund.CompletedAt)).ToList(),
            page, pageSize, total), ct);
    }
}
