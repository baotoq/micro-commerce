using FastEndpoints;
using FluentValidation;
using MicroCommerce.ApiService.Features.Accounts;
using MicroCommerce.ApiService.Features.Buying.Data;
using MicroCommerce.ApiService.Features.Catalog;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace MicroCommerce.ApiService.Features.Buying;

public sealed record GetCheckoutRequest(Guid Id);

public sealed class GetCheckoutEndpoint(ICurrentAccount currentAccount, BuyingDbContext db) : Endpoint<GetCheckoutRequest, CheckoutResponse>
{
    public override void Configure()
    {
        Get("/checkouts/{id}");
        Summary(s =>
        {
            s.Summary = "One of the signed-in Buyer's Checkouts";
            s.Responses[401] = "Not signed in.";
            s.Responses[404] = "No such Checkout among the Buyer's own.";
        });
    }

    public override async Task HandleAsync(GetCheckoutRequest req, CancellationToken ct)
    {
        if (!currentAccount.TryGet(out var account))
        {
            await Send.UnauthorizedAsync(ct);
            return;
        }

        var id = CheckoutId.From(req.Id);
        var checkout = await db.Checkouts.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id && c.AccountId == account.Id, ct);
        if (checkout is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        await Send.OkAsync(CheckoutResponse.From(checkout), ct);
    }
}

public sealed record ListCheckoutsRequest(int? Page, int? PageSize);

public sealed class ListCheckoutsValidator : Validator<ListCheckoutsRequest>
{
    public ListCheckoutsValidator()
    {
        RuleFor(x => x.Page).GreaterThanOrEqualTo(1).WithMessage("page must be 1 or more.");
        RuleFor(x => x.PageSize).GreaterThanOrEqualTo(1).WithMessage("pageSize must be 1 or more.");
    }
}

public sealed class ListCheckoutsEndpoint(ICurrentAccount currentAccount, BuyingDbContext db)
    : Endpoint<ListCheckoutsRequest, PagedResponse<CheckoutResponse>>
{
    public override void Configure()
    {
        Get("/checkouts");
        Summary(s =>
        {
            s.Summary = "The signed-in Buyer's Checkouts, newest first";
            s.Responses[400] = "page or pageSize below 1.";
            s.Responses[401] = "Not signed in.";
        });
    }

    public override async Task HandleAsync(ListCheckoutsRequest req, CancellationToken ct)
    {
        if (!currentAccount.TryGet(out var account))
        {
            await Send.UnauthorizedAsync(ct);
            return;
        }

        var (page, pageSize) = Paging.Normalize(req.Page, req.PageSize);
        var own = db.Checkouts.AsNoTracking().Where(c => c.AccountId == account.Id);
        var total = await own.CountAsync(ct);
        var checkouts = await own
            .OrderByDescending(c => c.PlacedAt).ThenByDescending(c => c.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync(ct);

        await Send.OkAsync(new PagedResponse<CheckoutResponse>(checkouts.Select(CheckoutResponse.From).ToList(), page, pageSize, total), ct);
    }
}
