using FastEndpoints;
using FluentValidation;
using MicroCommerce.ApiService.Features.Accounts;
using MicroCommerce.ApiService.Features.Catalog;
using MicroCommerce.Domain.Buying;
using MicroCommerce.Domain.Catalog;

namespace MicroCommerce.ApiService.Features.Buying;

/// <summary>The signed-in Buyer's Cart (006).</summary>
public sealed class GetCartEndpoint(ICurrentAccount currentAccount, BuyerCart carts) : EndpointWithoutRequest<CartResponse>
{
    public override void Configure()
    {
        Get("/cart");
        Summary(s =>
        {
            s.Summary = "The signed-in Buyer's Cart, with live prices and Availability";
            s.Responses[401] = "Not signed in.";
        });
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        if (!currentAccount.TryGet(out var account))
        {
            await Send.UnauthorizedAsync(ct);
            return;
        }

        var view = await carts.ViewAsync(await carts.LoadAsync(account.Id, ct), ct);
        await Send.OkAsync(view.Response, ct);
    }
}

public sealed record AddCartLineRequest(Guid VariantId, int Quantity);

public sealed class AddCartLineValidator : Validator<AddCartLineRequest>
{
    public AddCartLineValidator()
    {
        RuleFor(x => x.VariantId).NotEmpty().WithMessage("variantId is required.");
        RuleFor(x => x.Quantity).InclusiveBetween(1, Cart.MaxQuantity).WithMessage($"quantity must be 1 to {Cart.MaxQuantity}.");
    }
}

/// <summary>Adds a Variant, or adds to its quantity. Stock isn't checked here: the Cart marks it (006 FR-010).</summary>
public sealed class AddCartLineEndpoint(ICurrentAccount currentAccount, BuyerCart carts, ICatalogLookup catalog)
    : Endpoint<AddCartLineRequest, CartResponse>
{
    public override void Configure()
    {
        Post("/cart/lines");
        Summary(s =>
        {
            s.Summary = "Add a Variant to the Cart";
            s.Responses[401] = "Not signed in.";
            s.Responses[404] = "Buyers can't see this Variant.";
            s.Responses[409] = "cart-conflict: another request changed the Cart.";
            s.Responses[422] = "The Cart is full, or the line would pass its largest quantity.";
        });
    }

    public override async Task HandleAsync(AddCartLineRequest req, CancellationToken ct)
    {
        if (!currentAccount.TryGet(out var account))
        {
            await Send.UnauthorizedAsync(ct);
            return;
        }

        var variantId = VariantId.From(req.VariantId);
        if (!(await catalog.GetOffersAsync([variantId], account.Id, ct)).ContainsKey(variantId))
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        var cart = await carts.LoadAsync(account.Id, ct);
        cart.Add(variantId, req.Quantity);
        await Send.ResultAsync(await carts.SaveAndShowAsync(cart, ct));
    }
}

public sealed record UpdateCartLineRequest(Guid VariantId, int Quantity);

public sealed class UpdateCartLineValidator : Validator<UpdateCartLineRequest>
{
    public UpdateCartLineValidator() =>
        RuleFor(x => x.Quantity).InclusiveBetween(1, Cart.MaxQuantity).WithMessage($"quantity must be 1 to {Cart.MaxQuantity}.");
}

public sealed class UpdateCartLineEndpoint(ICurrentAccount currentAccount, BuyerCart carts) : Endpoint<UpdateCartLineRequest, CartResponse>
{
    public override void Configure()
    {
        Put("/cart/lines/{variantId}");
        Summary(s =>
        {
            s.Summary = "Set a Cart line's quantity";
            s.Responses[401] = "Not signed in.";
            s.Responses[404] = "The Cart has no such line.";
            s.Responses[409] = "cart-conflict: another request changed the Cart.";
        });
    }

    public override async Task HandleAsync(UpdateCartLineRequest req, CancellationToken ct)
    {
        if (!currentAccount.TryGet(out var account))
        {
            await Send.UnauthorizedAsync(ct);
            return;
        }

        var cart = await carts.LoadAsync(account.Id, ct);
        if (!cart.SetQuantity(VariantId.From(req.VariantId), req.Quantity))
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        await Send.ResultAsync(await carts.SaveAndShowAsync(cart, ct));
    }
}

public sealed record RemoveCartLineRequest(Guid VariantId);

public sealed class RemoveCartLineEndpoint(ICurrentAccount currentAccount, BuyerCart carts) : Endpoint<RemoveCartLineRequest, CartResponse>
{
    public override void Configure()
    {
        Delete("/cart/lines/{variantId}");
        Summary(s =>
        {
            s.Summary = "Remove a Cart line";
            s.Responses[401] = "Not signed in.";
            s.Responses[404] = "The Cart has no such line.";
            s.Responses[409] = "cart-conflict: another request changed the Cart.";
        });
    }

    public override async Task HandleAsync(RemoveCartLineRequest req, CancellationToken ct)
    {
        if (!currentAccount.TryGet(out var account))
        {
            await Send.UnauthorizedAsync(ct);
            return;
        }

        var cart = await carts.LoadAsync(account.Id, ct);
        if (!cart.Remove(VariantId.From(req.VariantId)))
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        await Send.ResultAsync(await carts.SaveAndShowAsync(cart, ct));
    }
}
