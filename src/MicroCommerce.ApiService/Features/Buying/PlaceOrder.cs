using FastEndpoints;
using FluentValidation;
using MicroCommerce.ApiService.Features.Accounts;
using MicroCommerce.ApiService.Features.Buying.Data;
using MicroCommerce.ApiService.Features.Catalog;
using MicroCommerce.ApiService.Infrastructure;
using MicroCommerce.ApiService.Infrastructure.Data;
using MicroCommerce.Domain.Buying;
using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Order = MicroCommerce.Domain.Buying.Order;

namespace MicroCommerce.ApiService.Features.Buying;

public sealed record PlaceOrderRequest(DeliveryAddressDto DeliveryAddress, long ExpectedTotal);

public sealed class PlaceOrderValidator : Validator<PlaceOrderRequest>
{
    public PlaceOrderValidator()
    {
        RuleFor(x => x.ExpectedTotal).GreaterThan(0).WithMessage("expectedTotal must be above 0.");
        RuleFor(x => x.DeliveryAddress).NotNull().WithMessage("deliveryAddress is required.");
        When(x => x.DeliveryAddress is not null, () =>
        {
            Text(x => x.DeliveryAddress.RecipientName, "recipientName", DeliveryAddress.MaxRecipientNameLength);
            Text(x => x.DeliveryAddress.Street, "street", DeliveryAddress.MaxStreetLength);
            Text(x => x.DeliveryAddress.Ward, "ward", DeliveryAddress.MaxWardLength);
            RuleFor(x => x.DeliveryAddress.Phone).Must(DeliveryAddress.IsPhone).WithMessage("phone must be a valid phone number.");
            RuleFor(x => x.DeliveryAddress.Province).Must(p => DeliveryAddress.Provinces.Contains(p)).WithMessage("province must be one of the 34 provinces.");
        });
    }

    private void Text(System.Linq.Expressions.Expression<Func<PlaceOrderRequest, string>> field, string name, int maxLength) =>
        RuleFor(field).Must(v => v?.Trim().Length is > 0 && v.Trim().Length <= maxLength)
            .WithMessage($"{name} is required and at most {maxLength} characters.");
}

/// <summary>
/// Places an Order from the signed-in Buyer's Cart, all or nothing. The order of
/// the steps is what makes a crash between them safe: whatever was held is released by its workflow or its deadline.
/// </summary>
public sealed class PlaceOrderEndpoint(
    ICurrentAccount currentAccount,
    BuyingDbContext db,
    BuyerCart carts,
    StockHold stock,
    IOptions<BuyingOptions> options,
    TimeProvider timeProvider,
    BuyingMetrics metrics) : Endpoint<PlaceOrderRequest, OrderResponse>
{
    public override void Configure()
    {
        Post("/orders");
        Summary(s =>
        {
            s.Summary = "Place an Order from the Cart";
            s.Responses[201] = "The Order was placed: its stock is held and the Cart is empty.";
            s.Responses[400] = "A field is missing or invalid.";
            s.Responses[401] = "Not signed in.";
            s.Responses[409] = "order-open, cart-empty, cart-lines-not-buyable, order-total-changed or cart-conflict.";
            s.Responses[503] = "order-unavailable: the payment window couldn't be started.";
        });
    }

    public override async Task HandleAsync(PlaceOrderRequest req, CancellationToken ct)
    {
        if (!currentAccount.TryGet(out var account))
        {
            await Send.UnauthorizedAsync(ct);
            return;
        }

        // Friendly checks first; the unique index and the Cart's version settle races.
        if (await OpenOrderAsync(account.Id, ct) is { } open)
        {
            await Send.ResultAsync(OrderOpen(open));
            return;
        }

        var cart = await carts.LoadAsync(account.Id, ct);
        if (cart.Lines.Count == 0)
        {
            await Send.ResultAsync(Problems.Conflict(Problems.CartEmpty));
            return;
        }

        var view = await carts.ViewAsync(cart, ct);
        var marked = view.Response.Lines
            .Where(l => l.Reason is not null)
            .Select(l => new OrderLineProblem(l.ProductId, l.Reason!.Value, l.Availability))
            .ToList();
        if (marked.Count > 0)
        {
            await Send.ResultAsync(NotBuyable(marked));
            return;
        }

        if (view.Response.Total != req.ExpectedTotal)
        {
            await Send.ResultAsync(Problems.Conflict(Problems.OrderTotalChanged));
            return;
        }

        var address = req.DeliveryAddress;
        var order = Order.Place(
            OrderId.New(),
            account.Id,
            new DeliveryAddress(address.RecipientName, address.Phone, address.Street, address.Ward, address.Province),
            cart.Lines.Select(l => Purchase(view.Offers[l.ProductId], l.Quantity)).ToList(),
            Money.From(options.Value.ShippingFee),
            timeProvider.GetUtcNow(),
            options.Value.PaymentWindow);

        var shortfalls = await stock.ReserveAsync(order, ct);
        if (shortfalls.Count > 0)
        {
            await Send.ResultAsync(NotBuyable(shortfalls.Select(s => new OrderLineProblem(
                s.ProductId.Value,
                s.Availability is null ? CartLineReason.Unavailable : CartLineReason.NotEnoughAvailable,
                s.Availability))));
            return;
        }

        if (!await stock.TryStartWindowAsync(order, ct))
        {
            await Send.ResultAsync(Problems.OrderUnavailableResult());
            return;
        }

        db.Orders.Add(order);
        cart.Empty();
        if (await SaveAsync(order, ct) is { } refusal)
        {
            await Send.ResultAsync(refusal);
            return;
        }

        metrics.Placed();
        Logger.LogInformation("Order {OrderId} placed for Account {AccountId}", order.Id, account.Id);
        HttpContext.Response.Headers.Location = $"/api/orders/{order.Id.Value}";
        await Send.ResponseAsync(OrderResponse.From(order), StatusCodes.Status201Created, ct);
    }

    /// <summary>Saves the Order and the emptied Cart. When another request was faster, frees the stock and says why.</summary>
    private async Task<IResult?> SaveAsync(Order order, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return null;
        }
        catch (Exception e)
        {
            await stock.EndWindowAsync(order.Id);
            if (e is not DbUpdateException update) throw;
            if (update.UniqueViolationConstraint() == OrderIndexes.OneOpenPerAccount) return OrderOpen(await OpenOrderAsync(order.AccountId, ct));
            if (update is not DbUpdateConcurrencyException) throw;
            return Problems.Conflict(Problems.CartConflict);
        }
    }

    private static PurchaseLine Purchase(ProductOffer offer, int quantity) => new(
        offer.ProductId, offer.ProductName, offer.UnitPrice, quantity);

    private Task<OrderId?> OpenOrderAsync(AccountId accountId, CancellationToken ct) =>
        db.Orders.AsNoTracking()
            .Where(o => o.AccountId == accountId && o.Status == OrderStatus.AwaitingPayment)
            .Select(c => (OrderId?)c.Id)
            .SingleOrDefaultAsync(ct);

    /// <summary>Points the Buyer to the open Order; its ID is null when it expired in the meantime.</summary>
    private static IResult OrderOpen(OrderId? open) =>
        Problems.Conflict(Problems.OrderOpen, new() { ["orderId"] = open?.Value });

    private static IResult NotBuyable(IEnumerable<OrderLineProblem> lines) =>
        Problems.Conflict(Problems.CartLinesNotBuyable, new() { ["lines"] = lines.ToList() });
}
