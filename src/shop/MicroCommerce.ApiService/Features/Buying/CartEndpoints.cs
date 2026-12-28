using FastEndpoints;
using FluentValidation;
using MicroCommerce.ApiService.Features.Accounts;
using MicroCommerce.ApiService.Features.Buying.Catalog;
using MicroCommerce.Domain.Buying;
using MicroCommerce.Domain.SharedKernel;

namespace MicroCommerce.ApiService.Features.Buying;

/// <summary>The signed-in Buyer's Cart.</summary>
public sealed class GetCartEndpoint(ICurrentAccount currentAccount, BuyerCart carts) : EndpointWithoutRequest<CartResponse>
{
    public override void Configure()
    {
        Get("/cart");
        Summary(s =>
        {
            s.Summary = "The signed-in Buyer's Cart, with live prices and Availability";
            s.Responses[401] = "Not signed in.";
            s.Responses[503] = "catalog-unavailable: the prices can't be read now.";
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

public sealed record AddCartLineRequest(Guid ProductId, int Quantity);

public sealed class AddCartLineValidator : Validator<AddCartLineRequest>
{
    public AddCartLineValidator()
    {
        RuleFor(x => x.ProductId).NotEmpty().WithMessage("productId is required.");
        RuleFor(x => x.Quantity).InclusiveBetween(1, Cart.MaxQuantity).WithMessage($"quantity must be 1 to {Cart.MaxQuantity}.");
    }
}

/// <summary>Adds a Product, or adds to its quantity. Stock isn't checked here: the Cart marks it.</summary>
public sealed class AddCartLineEndpoint(ICurrentAccount currentAccount, BuyerCart carts, ICatalogClient catalog)
    : Endpoint<AddCartLineRequest, CartResponse>
{
    public override void Configure()
    {
        Post("/cart/lines");
        Summary(s =>
        {
            s.Summary = "Add a Product to the Cart";
            s.Responses[401] = "Not signed in.";
            s.Responses[404] = "Buyers can't see this Product.";
            s.Responses[409] = "cart-conflict: another request changed the Cart.";
            s.Responses[422] = "The Cart is full, or the line would pass its largest quantity.";
            s.Responses[503] = "catalog-unavailable: the prices can't be read now.";
        });
    }

    public override async Task HandleAsync(AddCartLineRequest req, CancellationToken ct)
    {
        if (!currentAccount.TryGet(out var account))
        {
            await Send.UnauthorizedAsync(ct);
            return;
        }

        var productId = ProductId.From(req.ProductId);
        if (!(await catalog.GetProductsAsync([productId], ct)).ContainsKey(productId))
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        var cart = await carts.LoadAsync(account.Id, ct);
        cart.Add(productId, req.Quantity);
        await Send.ResultAsync(await carts.SaveAndShowAsync(cart, ct));
    }
}

public sealed record UpdateCartLineRequest(Guid ProductId, int Quantity);

public sealed class UpdateCartLineValidator : Validator<UpdateCartLineRequest>
{
    public UpdateCartLineValidator() =>
        RuleFor(x => x.Quantity).InclusiveBetween(1, Cart.MaxQuantity).WithMessage($"quantity must be 1 to {Cart.MaxQuantity}.");
}

public sealed class UpdateCartLineEndpoint(ICurrentAccount currentAccount, BuyerCart carts) : Endpoint<UpdateCartLineRequest, CartResponse>
{
    public override void Configure()
    {
        Put("/cart/lines/{productId}");
        Summary(s =>
        {
            s.Summary = "Set a Cart line's quantity";
            s.Responses[401] = "Not signed in.";
            s.Responses[404] = "The Cart has no such line.";
            s.Responses[409] = "cart-conflict: another request changed the Cart.";
            s.Responses[503] = "catalog-unavailable: the prices can't be read now.";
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
        if (!cart.SetQuantity(ProductId.From(req.ProductId), req.Quantity))
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        await Send.ResultAsync(await carts.SaveAndShowAsync(cart, ct));
    }
}

public sealed record RemoveCartLineRequest(Guid ProductId);

public sealed class RemoveCartLineEndpoint(ICurrentAccount currentAccount, BuyerCart carts) : Endpoint<RemoveCartLineRequest, CartResponse>
{
    public override void Configure()
    {
        Delete("/cart/lines/{productId}");
        Summary(s =>
        {
            s.Summary = "Remove a Cart line";
            s.Responses[401] = "Not signed in.";
            s.Responses[404] = "The Cart has no such line.";
            s.Responses[409] = "cart-conflict: another request changed the Cart.";
            s.Responses[503] = "catalog-unavailable: the prices can't be read now.";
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
        if (!cart.Remove(ProductId.From(req.ProductId)))
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        await Send.ResultAsync(await carts.SaveAndShowAsync(cart, ct));
    }
}
