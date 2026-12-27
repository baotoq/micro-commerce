using FastEndpoints;
using FluentValidation;
using MicroCommerce.ApiService.Features.Accounts;
using MicroCommerce.ApiService.Features.Buying.Data;
using MicroCommerce.ApiService.Features.Buying.Vouchers;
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

namespace MicroCommerce.ApiService.Features.Buying;

public sealed record PlaceCheckoutRequest(DeliveryAddressDto DeliveryAddress, long ExpectedTotal, IReadOnlyList<VoucherChoice>? Vouchers = null);

public sealed class PlaceCheckoutValidator : Validator<PlaceCheckoutRequest>
{
    public PlaceCheckoutValidator()
    {
        RuleFor(x => x.ExpectedTotal).GreaterThan(0).WithMessage("expectedTotal must be above 0.");
        RuleFor(x => x.Vouchers).MustBeVoucherChoices();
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

    private void Text(System.Linq.Expressions.Expression<Func<PlaceCheckoutRequest, string>> field, string name, int maxLength) =>
        RuleFor(field).Must(v => v?.Trim().Length is > 0 && v.Trim().Length <= maxLength)
            .WithMessage($"{name} is required and at most {maxLength} characters.");
}

/// <summary>
/// Places a Checkout from the signed-in Buyer's Cart, all or nothing (008 FR-003 to FR-006). The order of
/// the steps is what makes a crash between them safe: see 008 plan R3.
/// </summary>
public sealed class PlaceCheckoutEndpoint(
    ICurrentAccount currentAccount,
    BuyingDbContext db,
    BuyerCart carts,
    VoucherDesk desk,
    IStockReservations reservations,
    ITemporalClient temporal,
    IOptions<BuyingOptions> options,
    TimeProvider timeProvider,
    BuyingMetrics metrics,
    ILogger<PlaceCheckoutEndpoint> logger) : Endpoint<PlaceCheckoutRequest, CheckoutResponse>
{
    // Cleaning up must finish even when the Buyer has gone, but never hang.
    private static readonly TimeSpan CleanupTimeout = TimeSpan.FromSeconds(10);

    public override void Configure()
    {
        Post("/checkouts");
        Summary(s =>
        {
            s.Summary = "Place a Checkout from the Cart";
            s.Responses[201] = "The Checkout was placed: its stock is held and the Cart is empty.";
            s.Responses[400] = "A field is missing or invalid.";
            s.Responses[401] = "Not signed in.";
            s.Responses[409] = "checkout-open, cart-empty, cart-lines-not-buyable, vouchers-not-usable, checkout-total-changed or cart-conflict.";
            s.Responses[503] = "checkout-unavailable: the payment window couldn't be started.";
        });
    }

    public override async Task HandleAsync(PlaceCheckoutRequest req, CancellationToken ct)
    {
        if (!currentAccount.TryGet(out var account))
        {
            await Send.UnauthorizedAsync(ct);
            return;
        }

        // Friendly checks first; the unique index and the Cart's version settle races.
        if (await OpenCheckoutAsync(account.Id, ct) is { } open)
        {
            await Send.ResultAsync(CheckoutOpen(open));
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
            .Select(l => new CheckoutLineProblem(l.VariantId, l.Reason!.Value, l.Availability))
            .ToList();
        if (marked.Count > 0)
        {
            await Send.ResultAsync(NotBuyable(marked));
            return;
        }

        var vouchers = await desk.CheckAsync(account.Id, view.Subtotals, req.Vouchers ?? [], ct);
        if (vouchers.Any(v => v.Refusal is not null))
        {
            await Send.ResultAsync(VouchersNotUsable(vouchers));
            return;
        }

        if (view.Response.Total - vouchers.Sum(v => v.Discount) != req.ExpectedTotal)
        {
            await Send.ResultAsync(Problems.Conflict(Problems.CheckoutTotalChanged));
            return;
        }

        var address = req.DeliveryAddress;
        var checkout = Checkout.Place(
            CheckoutId.New(),
            account.Id,
            new DeliveryAddress(address.RecipientName, address.Phone, address.Street, address.Ward, address.Province),
            cart.Lines.Select(l => Purchase(view.Offers[l.VariantId], l.Quantity)).ToList(),
            Money.From(options.Value.ShippingFee),
            timeProvider.GetUtcNow(),
            options.Value.PaymentWindow,
            vouchers.Select(v => v.Usable!).ToList());

        var shortfalls = await reservations.ReserveAsync(
            checkout.Id,
            account.Id,
            cart.Lines.ToDictionary(l => l.VariantId, l => new ReservationLine(l.Quantity, view.Offers[l.VariantId].FlashSale?.FlashSaleId)),
            checkout.ExpiresAt + options.Value.ReservationGrace,
            ct);
        if (shortfalls.Count > 0)
        {
            await Send.ResultAsync(NotBuyable(shortfalls.Select(s => new CheckoutLineProblem(
                s.VariantId.Value,
                s.Availability is null ? CartLineReason.Unavailable
                    : s.FlashSale ? CartLineReason.FlashSaleLimit
                    : CartLineReason.NotEnoughAvailable,
                s.Availability))));
            return;
        }

        if (!await TryStartWorkflowAsync(checkout, ct))
        {
            await Send.ResultAsync(Problems.CheckoutUnavailableResult());
            return;
        }

        db.Checkouts.Add(checkout);
        cart.Empty();
        IResult? refused;
        try
        {
            refused = await SaveAsync(checkout, view.Subtotals, vouchers, ct);
        }
        catch (Exception e)
        {
            await EndWorkflowAsync(checkout.Id);
            if (e is not DbUpdateException update) throw;
            if (update.UniqueViolationConstraint() == CheckoutIndexes.OneOpenPerAccount)
            {
                await Send.ResultAsync(CheckoutOpen(await OpenCheckoutAsync(account.Id, ct)));
                return;
            }

            if (update is not DbUpdateConcurrencyException) throw;
            await Send.ResultAsync(Problems.Conflict(Problems.CartConflict));
            return;
        }

        if (refused is not null)
        {
            await EndWorkflowAsync(checkout.Id);
            await Send.ResultAsync(refused);
            return;
        }

        metrics.Placed();
        logger.LogInformation("Checkout {CheckoutId} placed for Account {AccountId}", checkout.Id, account.Id);
        HttpContext.Response.Headers.Location = $"/api/checkouts/{checkout.Id.Value}";
        await Send.ResponseAsync(CheckoutResponse.From(checkout), StatusCodes.Status201Created, ct);
    }

    private static PurchaseLine Purchase(VariantOffer offer, int quantity) => new(
        offer.MerchantId, offer.ShopName, offer.ProductId, offer.VariantId, offer.ProductName, offer.OptionValues, offer.UnitPrice, quantity);

    private Task<CheckoutId?> OpenCheckoutAsync(AccountId accountId, CancellationToken ct) =>
        db.Checkouts.AsNoTracking()
            .Where(c => c.AccountId == accountId && c.Status == CheckoutStatus.AwaitingPayment)
            .Select(c => (CheckoutId?)c.Id)
            .SingleOrDefaultAsync(ct);

    /// <summary>Points the Buyer to the open Checkout; its ID is null when it expired in the meantime.</summary>
    private static IResult CheckoutOpen(CheckoutId? open) =>
        Problems.Conflict(Problems.CheckoutOpen, new() { ["checkoutId"] = open?.Value });

    /// <summary>
    /// Saves the Checkout and the emptied Cart, and with that uses the Vouchers. They are checked again under
    /// their locks, so the last use goes to one Checkout only (022 FR-006). Returns the refusal when one fell through.
    /// </summary>
    private Task<IResult?> SaveAsync(
        Checkout checkout, IReadOnlyDictionary<MerchantId, long> subtotals, IReadOnlyList<CheckedVoucher> vouchers, CancellationToken ct) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async Task<IResult?> () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            if (vouchers.Count > 0)
            {
                await desk.LockAsync(vouchers.Select(v => v.Usable!.Id), ct);
                var now = await desk.CheckAsync(checkout.AccountId, subtotals, vouchers.Select(v => v.Choice).ToList(), ct);
                if (now.Any(v => v.Refusal is not null)) return VouchersNotUsable(now);
                // Its Merchant changed it just now.
                if (!now.Select(v => v.Discount).SequenceEqual(vouchers.Select(v => v.Discount))) return Problems.Conflict(Problems.CheckoutTotalChanged);
            }

            // Accepted only once committed, so that a retry saves everything again.
            await db.SaveChangesAsync(acceptAllChangesOnSuccess: false, ct);
            await transaction.CommitAsync(ct);
            db.ChangeTracker.AcceptAllChanges();
            return null;
        });

    private static IResult VouchersNotUsable(IEnumerable<CheckedVoucher> vouchers) =>
        Problems.Conflict(Problems.VouchersNotUsable, new() { ["vouchers"] = vouchers.Where(v => v.Refusal is not null).Select(v => v.ToResponse()).ToList() });

    private static IResult NotBuyable(IEnumerable<CheckoutLineProblem> lines) =>
        Problems.Conflict(Problems.CartLinesNotBuyable, new() { ["lines"] = lines.ToList() });

    /// <summary>Starts the payment window. When it can't, frees the stock again and returns false.</summary>
    private async Task<bool> TryStartWorkflowAsync(Checkout checkout, CancellationToken ct)
    {
        try
        {
            await temporal.StartWorkflowAsync(
                (CheckoutWorkflow wf) => wf.RunAsync(checkout.Id.Value, checkout.ExpiresAt),
                new WorkflowOptions(CheckoutWorkflow.WorkflowId(checkout.Id), CheckoutWorkflow.TaskQueue)
                {
                    Rpc = new RpcOptions { CancellationToken = ct, Timeout = CleanupTimeout },
                });
            return true;
        }
        catch (Exception e)
        {
            logger.LogError(e, "The payment window of Checkout {CheckoutId} couldn't be started", checkout.Id);
            using var cleanup = new CancellationTokenSource(CleanupTimeout);
            // If this fails too, the Reservations lapse by themselves.
            await reservations.ReleaseAsync(checkout.Id, cleanup.Token);
            if (e is not RpcException) throw;
            return false;
        }
    }

    /// <summary>The Checkout wasn't saved: let its workflow release the stock now instead of at the deadline.</summary>
    private async Task EndWorkflowAsync(CheckoutId id)
    {
        try
        {
            await temporal.GetWorkflowHandle<CheckoutWorkflow>(CheckoutWorkflow.WorkflowId(id))
                .SignalAsync(wf => wf.PaymentWindowElapsedAsync(), new() { Rpc = new RpcOptions { Timeout = CleanupTimeout } });
        }
        catch (RpcException e)
        {
            logger.LogWarning(e, "Checkout {CheckoutId} wasn't saved; its stock is released when the payment window lapses", id);
        }
    }
}
