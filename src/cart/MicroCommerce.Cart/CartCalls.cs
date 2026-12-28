using Grpc.Core;
using MicroCommerce.Carts.Data;
using MicroCommerce.ServiceDefaults.Calls;
using MicroCommerce.ServiceDefaults.Data;
using MicroCommerce.Contracts.Cart.V1;
using MicroCommerce.Carts.Domain;
using Microsoft.EntityFrameworkCore;
using CartLine = MicroCommerce.Contracts.Cart.V1.CartLine;

namespace MicroCommerce.Carts;

/// <summary>What Checkout asks of a Cart (040 FR-004).</summary>
public sealed class CartCalls(CartDbContext db, BuyerCart carts) : CartService.CartServiceBase
{
    // The Buyer changes the Cart by hand, so a call hardly ever loses twice.
    private const int MaxTries = 5;

    public override async Task<GetCartResponse> GetCart(GetCartRequest request, ServerCallContext context)
    {
        var accountId = AccountId.From(GrpcRequests.ReadId(request.AccountId, "account_id"));
        var cart = await carts.LoadAsync(accountId, context.CancellationToken);
        var response = new GetCartResponse();
        response.Lines.AddRange(cart.Lines.Select(l => new CartLine { ProductId = l.ProductId.Value.ToString(), Quantity = l.Quantity }));
        return response;
    }

    public override async Task<RemovePurchaseResponse> RemovePurchase(RemovePurchaseRequest request, ServerCallContext context)
    {
        var orderId = OrderId.From(GrpcRequests.ReadId(request.OrderId, "order_id"));
        var accountId = AccountId.From(GrpcRequests.ReadId(request.AccountId, "account_id"));
        var bought = request.Lines.Select(l => (ProductId.From(GrpcRequests.ReadId(l.ProductId, "lines.product_id")), l.Quantity)).ToList();

        var tries = 1;
        while (!await TryRemoveAsync(tries == MaxTries))
        {
            // Each pause is longer, so that a burst of changes, such as quick clicks on "+", is over before the last try.
            await Task.Delay(TimeSpan.FromMilliseconds(10 << tries), context.CancellationToken);
            tries++;
        }

        return new RemovePurchaseResponse();

        // False when somebody else was faster and it is worth another look.
        async Task<bool> TryRemoveAsync(bool isLast)
        {
            db.ChangeTracker.Clear();
            if (await db.Purchases.AnyAsync(p => p.OrderId == orderId, context.CancellationToken)) return true;

            var cart = await carts.LoadAsync(accountId, context.CancellationToken);
            cart.RemovePurchase(bought);
            // In the same transaction, so that the Order is remembered exactly when the Cart has changed.
            db.Purchases.Add(new Purchase(orderId));
            try
            {
                await db.SaveChangesAsync(context.CancellationToken);
                return true;
            }
            catch (DbUpdateException e) when (!isLast && (e is DbUpdateConcurrencyException || e.IsUniqueViolation()))
            {
                // The Buyer changed the Cart in between, or the same call was faster.
                return false;
            }
        }
    }
}
