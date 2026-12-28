using FastEndpoints;
using FluentValidation;
using MicroCommerce.ApiService.Features.Accounts;
using MicroCommerce.ApiService.Features.Buying.Data;
using MicroCommerce.ApiService.Features.Catalog;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace MicroCommerce.ApiService.Features.Buying;

public sealed record GetOrderRequest(Guid Id);

public sealed class GetOrderEndpoint(ICurrentAccount currentAccount, BuyingDbContext db) : Endpoint<GetOrderRequest, OrderResponse>
{
    public override void Configure()
    {
        Get("/orders/{id}");
        Summary(s =>
        {
            s.Summary = "One of the signed-in Buyer's Orders";
            s.Responses[401] = "Not signed in.";
            s.Responses[404] = "No such Order among the Buyer's own.";
        });
    }

    public override async Task HandleAsync(GetOrderRequest req, CancellationToken ct)
    {
        if (!currentAccount.TryGet(out var account))
        {
            await Send.UnauthorizedAsync(ct);
            return;
        }

        var id = OrderId.From(req.Id);
        var order = await db.Orders.AsNoTracking().SingleOrDefaultAsync(o => o.Id == id && o.AccountId == account.Id, ct);
        if (order is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        await Send.OkAsync(OrderResponse.From(order), ct);
    }
}

public sealed record ListOrdersRequest(int? Page, int? PageSize);

public sealed class ListOrdersValidator : Validator<ListOrdersRequest>
{
    public ListOrdersValidator()
    {
        RuleFor(x => x.Page).GreaterThanOrEqualTo(1).WithMessage("page must be 1 or more.");
        RuleFor(x => x.PageSize).GreaterThanOrEqualTo(1).WithMessage("pageSize must be 1 or more.");
    }
}

public sealed class ListOrdersEndpoint(ICurrentAccount currentAccount, BuyingDbContext db)
    : Endpoint<ListOrdersRequest, PagedResponse<OrderResponse>>
{
    public override void Configure()
    {
        Get("/orders");
        Summary(s =>
        {
            s.Summary = "The signed-in Buyer's Orders, newest first";
            s.Responses[400] = "page or pageSize below 1.";
            s.Responses[401] = "Not signed in.";
        });
    }

    public override async Task HandleAsync(ListOrdersRequest req, CancellationToken ct)
    {
        if (!currentAccount.TryGet(out var account))
        {
            await Send.UnauthorizedAsync(ct);
            return;
        }

        var (page, pageSize) = Paging.Normalize(req.Page, req.PageSize);
        var own = db.Orders.AsNoTracking().Where(o => o.AccountId == account.Id);
        var total = await own.CountAsync(ct);
        var orders = await own
            .OrderByDescending(o => o.PlacedAt).ThenByDescending(o => o.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync(ct);

        await Send.OkAsync(new PagedResponse<OrderResponse>(orders.Select(OrderResponse.From).ToList(), page, pageSize, total), ct);
    }
}
