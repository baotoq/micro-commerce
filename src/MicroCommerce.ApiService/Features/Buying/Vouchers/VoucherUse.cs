using FastEndpoints;
using FluentValidation;
using MicroCommerce.ApiService.Features.Accounts;
using MicroCommerce.ApiService.Features.Buying.Data;
using MicroCommerce.Domain.Buying;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace MicroCommerce.ApiService.Features.Buying.Vouchers;

/// <summary>A code as the Buyer typed it. Codes are unique only within a Merchant, so it names that too.</summary>
public sealed record VoucherChoice(Guid MerchantId, string Code);

/// <summary>
/// What a Voucher does for the Checkout. <see cref="Reason"/> says why it can't be used, and is null when it can;
/// <see cref="MinimumSpend"/> is there only when that is what is missing.
/// </summary>
public sealed record VoucherResult(Guid MerchantId, string Code, long Discount, string? Reason, long? MinimumSpend);

/// <summary>A choice looked up: the Voucher when it can be used, or else why not.</summary>
public sealed record CheckedVoucher(VoucherChoice Choice, Voucher? Usable, long Discount, VoucherRefusal? Refusal, long? MinimumSpend = null)
{
    public VoucherResult ToResponse() => new(Choice.MerchantId, Usable?.Code.Value ?? Choice.Code, Discount, Refusal?.ToString(), MinimumSpend);
}

internal static class VoucherChoiceRules
{
    /// <summary>At most one Voucher per Merchant (022 FR-004). A malformed code is simply unknown.</summary>
    public static void MustBeVoucherChoices<T>(this IRuleBuilder<T, IReadOnlyList<VoucherChoice>?> rule) =>
        rule.Must(v => v is null || (v.Count <= Cart.MaxLines && v.All(c => c?.Code is not null) && v.DistinctBy(c => c.MerchantId).Count() == v.Count))
            .WithMessage("vouchers must have a code each, and at most one per Merchant.");
}

/// <summary>Looks up the Vouchers a Buyer wants to use, and how often Vouchers are used.</summary>
public sealed class VoucherDesk(BuyingDbContext db, TimeProvider timeProvider)
{
    /// <param name="subtotals">What the Order lines of each Merchant add up to.</param>
    public async Task<IReadOnlyList<CheckedVoucher>> CheckAsync(
        AccountId accountId, IReadOnlyDictionary<MerchantId, long> subtotals, IReadOnlyList<VoucherChoice> choices, CancellationToken ct)
    {
        if (choices.Count == 0) return [];

        var merchantIds = choices.Select(c => MerchantId.From(c.MerchantId)).ToList();
        var codes = choices.Select(c => VoucherCode.TryFrom(c.Code, out var code) ? code : (VoucherCode?)null).OfType<VoucherCode>().ToList();
        // Every code with every Merchant; the lookup below picks the pairs that were asked for.
        var vouchers = (await db.Vouchers.AsNoTracking()
            .Where(v => merchantIds.Contains(v.MerchantId) && codes.Contains(v.Code))
            .ToListAsync(ct)).ToDictionary(v => (v.MerchantId, v.Code));
        var uses = await UsesAsync(vouchers.Values.Select(v => v.Id).ToList(), accountId, ct);

        var now = timeProvider.GetUtcNow();
        return choices.Select(choice =>
        {
            var merchantId = MerchantId.From(choice.MerchantId);
            if (!VoucherCode.TryFrom(choice.Code, out var code) || !vouchers.TryGetValue((merchantId, code), out var voucher))
                return new CheckedVoucher(choice, null, 0, VoucherRefusal.Unknown);

            var subtotal = subtotals.GetValueOrDefault(merchantId);
            return voucher.RefusalFor(subtotal, uses.GetValueOrDefault(voucher.Id), now) is { } refusal
                ? new CheckedVoucher(choice, null, 0, refusal, refusal == VoucherRefusal.BelowMinimum ? voucher.MinimumSpend?.Value : null)
                : new CheckedVoucher(choice, voucher, voucher.Discount.Of(subtotal), null);
        }).ToList();
    }

    /// <summary>How often each Voucher is used now. One that nobody uses is absent.</summary>
    /// <param name="accountId">Whose uses to count apart; null for nobody's.</param>
    public async Task<IReadOnlyDictionary<VoucherId, VoucherUses>> UsesAsync(
        IReadOnlyCollection<VoucherId> voucherIds, AccountId? accountId, CancellationToken ct)
    {
        if (voucherIds.Count == 0) return new Dictionary<VoucherId, VoucherUses>();

        var ids = voucherIds.Select(id => (VoucherId?)id).ToList();
        return await db.Checkouts.AsNoTracking()
            .Where(Checkout.CountsAsVoucherUse)
            .SelectMany(c => c.Merchants, (c, m) => new { c.AccountId, m.VoucherId })
            .Where(x => ids.Contains(x.VoucherId))
            .GroupBy(x => x.VoucherId)
            .Select(g => new { g.Key, Total = g.Count(), ByAccount = g.Count(x => x.AccountId == accountId) })
            .ToDictionaryAsync(x => x.Key!.Value, x => new VoucherUses(x.Total, x.ByAccount), ct);
    }

    /// <summary>
    /// Locks the Vouchers until the transaction ends, so that their uses can't change between counting them and
    /// saving. In ID order, so those who share Vouchers queue instead of deadlocking.
    /// </summary>
    public async Task LockAsync(IEnumerable<VoucherId> voucherIds, CancellationToken ct)
    {
        var ids = voucherIds.Select(id => id.Value).ToArray();
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM buying.vouchers WHERE id = ANY({ids}) ORDER BY id FOR UPDATE", ct);
    }
}

public sealed record PreviewCheckoutRequest(IReadOnlyList<VoucherChoice> Vouchers);

public sealed class PreviewCheckoutValidator : Validator<PreviewCheckoutRequest>
{
    public PreviewCheckoutValidator()
    {
        RuleFor(x => x.Vouchers).NotNull().WithMessage("vouchers is required.");
        RuleFor(x => x.Vouchers).MustBeVoucherChoices();
    }
}

/// <summary>Totals over the Cart lines that can be bought, less the Vouchers that can be used.</summary>
public sealed record CheckoutPreviewResponse(
    long ItemsTotal, long DiscountTotal, long ShippingTotal, long Total, IReadOnlyList<VoucherResult> Vouchers);

/// <summary>What the Cart would cost with some Vouchers. It places and keeps nothing (022 User Story 1).</summary>
public sealed class PreviewCheckoutEndpoint(ICurrentAccount currentAccount, BuyerCart carts, VoucherDesk desk)
    : Endpoint<PreviewCheckoutRequest, CheckoutPreviewResponse>
{
    public override void Configure()
    {
        Post("/checkouts/preview");
        Summary(s =>
        {
            s.Summary = "What the Cart would cost with Vouchers";
            s.Description = "A Voucher that can't be used has a reason: Unknown, NotStarted, Ended, UsedUp, AlreadyUsed or BelowMinimum.";
            s.Responses[400] = "A code is missing, or a Merchant has more than one.";
            s.Responses[401] = "Not signed in.";
        });
    }

    public override async Task HandleAsync(PreviewCheckoutRequest req, CancellationToken ct)
    {
        if (!currentAccount.TryGet(out var account))
        {
            await Send.UnauthorizedAsync(ct);
            return;
        }

        var view = await carts.ViewAsync(await carts.LoadAsync(account.Id, ct), ct);
        var vouchers = await desk.CheckAsync(account.Id, view.Subtotals, req.Vouchers, ct);
        var discount = vouchers.Sum(v => v.Discount);
        var cart = view.Response;
        await Send.OkAsync(new CheckoutPreviewResponse(
            cart.ItemsTotal, discount, cart.ShippingTotal, cart.Total - discount, vouchers.Select(v => v.ToResponse()).ToList()), ct);
    }
}
