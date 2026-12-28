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
using Temporalio.Client;
using Temporalio.Exceptions;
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
    IStockReservations reservations,
    ITemporalClient temporal,
    IOptions<BuyingOptions> options,
    TimeProvider timeProvider,
    BuyingMetrics metrics,
    ILogger<PlaceOrderEndpoint> logger) : Endpoint<PlaceOrderRequest, OrderResponse>
{
    // Cleaning up must finish even when the Buyer has gone, but never hang.
    private static readonly TimeSpan CleanupTimeout = TimeSpan.FromSeconds(10);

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

        var shortfalls = await reservations.ReserveAsync(
            order.Id,
            cart.Lines.ToDictionary(l => l.ProductId, l => l.Quantity),
            order.ExpiresAt + options.Value.ReservationGrace,
            ct);
        if (shortfalls.Count > 0)
        {
            await Send.ResultAsync(NotBuyable(shortfalls.Select(s => new OrderLineProblem(
                s.ProductId.Value,
                s.Availability is null ? CartLineReason.Unavailable : CartLineReason.NotEnoughAvailable,
                s.Availability))));
            return;
        }

        if (!await TryStartWorkflowAsync(order, ct))
        {
            await Send.ResultAsync(Problems.OrderUnavailableResult());
            return;
        }

        db.Orders.Add(order);
        cart.Empty();
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (Exception e)
        {
            await EndWorkflowAsync(order.Id);
            if (e is not DbUpdateException update) throw;
            if (update.UniqueViolationConstraint() == OrderIndexes.OneOpenPerAccount)
            {
                await Send.ResultAsync(OrderOpen(await OpenOrderAsync(account.Id, ct)));
                return;
            }

            if (update is not DbUpdateConcurrencyException) throw;
            await Send.ResultAsync(Problems.Conflict(Problems.CartConflict));
            return;
        }

        metrics.Placed();
        logger.LogInformation("Order {OrderId} placed for Account {AccountId}", order.Id, account.Id);
        HttpContext.Response.Headers.Location = $"/api/orders/{order.Id.Value}";
        await Send.ResponseAsync(OrderResponse.From(order), StatusCodes.Status201Created, ct);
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

    /// <summary>Starts the payment window. When it can't, frees the stock again and returns false.</summary>
    private async Task<bool> TryStartWorkflowAsync(Order order, CancellationToken ct)
    {
        try
        {
            await temporal.StartWorkflowAsync(
                (OrderWorkflow wf) => wf.RunAsync(order.Id.Value, order.ExpiresAt),
                new WorkflowOptions(OrderWorkflow.WorkflowId(order.Id), OrderWorkflow.TaskQueue)
                {
                    Rpc = new RpcOptions { CancellationToken = ct, Timeout = CleanupTimeout },
                });
            return true;
        }
        catch (Exception e)
        {
            logger.LogError(e, "The payment window of Order {OrderId} couldn't be started", order.Id);
            using var cleanup = new CancellationTokenSource(CleanupTimeout);
            // If this fails too, the Reservations lapse by themselves.
            await reservations.ReleaseAsync(order.Id, cleanup.Token);
            if (e is not RpcException) throw;
            return false;
        }
    }

    /// <summary>The Order wasn't saved: let its workflow release the stock now instead of at the deadline.</summary>
    private async Task EndWorkflowAsync(OrderId id)
    {
        try
        {
            await temporal.GetWorkflowHandle<OrderWorkflow>(OrderWorkflow.WorkflowId(id))
                .SignalAsync(wf => wf.PaymentWindowElapsedAsync(), new() { Rpc = new RpcOptions { Timeout = CleanupTimeout } });
        }
        catch (RpcException e)
        {
            logger.LogWarning(e, "Order {OrderId} wasn't saved; its stock is released when the payment window lapses", id);
        }
    }
}
