using FastEndpoints;
using FluentValidation;
using MicroCommerce.ApiService.Features.Accounts;
using MicroCommerce.ApiService.Features.Buying.Data;
using MicroCommerce.ApiService.Features.Catalog;
using MicroCommerce.ApiService.Infrastructure;
using MicroCommerce.ApiService.Infrastructure.Data;
using MicroCommerce.Domain.Buying;
using MicroCommerce.Domain.Catalog;
using Microsoft.EntityFrameworkCore;

namespace MicroCommerce.ApiService.Features.Buying.Vouchers;

/// <summary>What a Merchant decides about a Voucher: either an amount, or a percentage with an optional limit.</summary>
public interface IVoucherTermsRequest
{
    string Code { get; }

    long? DiscountAmount { get; }

    int? DiscountPercent { get; }

    long? DiscountLimit { get; }

    long? MinimumSpend { get; }

    DateTimeOffset? StartsAt { get; }

    DateTimeOffset? EndsAt { get; }

    int? TotalUses { get; }

    int? UsesPerAccount { get; }
}

public sealed record CreateVoucherRequest(
    string Code, long? DiscountAmount, int? DiscountPercent, long? DiscountLimit, long? MinimumSpend,
    DateTimeOffset? StartsAt, DateTimeOffset? EndsAt, int? TotalUses, int? UsesPerAccount) : IVoucherTermsRequest;

public sealed record ChangeVoucherRequest(
    Guid Id, string Code, long? DiscountAmount, int? DiscountPercent, long? DiscountLimit, long? MinimumSpend,
    DateTimeOffset? StartsAt, DateTimeOffset? EndsAt, int? TotalUses, int? UsesPerAccount, int? Version) : IVoucherTermsRequest;

public sealed class CreateVoucherValidator : Validator<CreateVoucherRequest>
{
    public CreateVoucherValidator() => VoucherTermsRules.AddTo(this);
}

public sealed class ChangeVoucherValidator : Validator<ChangeVoucherRequest>
{
    public ChangeVoucherValidator()
    {
        VoucherTermsRules.AddTo(this);
        RuleFor(x => x.Version).NotNull().GreaterThan(0).WithMessage("version is required.");
    }
}

internal static class VoucherTermsRules
{
    public static void AddTo<T>(Validator<T> validator) where T : IVoucherTermsRequest
    {
        validator.RuleFor(x => x.Code).Must(c => VoucherCode.TryFrom(c ?? string.Empty, out _))
            .WithMessage($"code must be {VoucherCode.MinLength} to {VoucherCode.MaxLength} letters (A to Z) and digits.");
        validator.RuleFor(x => x.DiscountAmount).Must((x, amount) => amount is null != x.DiscountPercent is null)
            .WithMessage("Give either discountAmount or discountPercent.");
        validator.RuleFor(x => x.DiscountAmount).InclusiveBetween(1, Money.MaxValue).WithMessage("discountAmount must be above 0.");
        validator.RuleFor(x => x.DiscountPercent).InclusiveBetween(1, VoucherDiscount.MaxPercent)
            .WithMessage($"discountPercent must be 1 to {VoucherDiscount.MaxPercent}.");
        validator.RuleFor(x => x.DiscountLimit).InclusiveBetween(1, Money.MaxValue).WithMessage("discountLimit must be above 0.");
        validator.RuleFor(x => x.DiscountLimit).Null().When(x => x.DiscountPercent is null).WithMessage("discountLimit needs discountPercent.");
        validator.RuleFor(x => x.MinimumSpend).InclusiveBetween(0, Money.MaxValue).WithMessage("minimumSpend must be 0 or more.");
        validator.RuleFor(x => x.StartsAt).NotNull().WithMessage("startsAt is required.");
        validator.RuleFor(x => x.EndsAt).NotNull().WithMessage("endsAt is required.");
        validator.RuleFor(x => x.EndsAt).Must((x, end) => end > x.StartsAt)
            .When(x => x.StartsAt is not null && x.EndsAt is not null).WithMessage("endsAt must be after startsAt.");
        validator.RuleFor(x => x.TotalUses).NotNull().InclusiveBetween(1, Voucher.MaxUses).WithMessage($"totalUses must be 1 to {Voucher.MaxUses}.");
        validator.RuleFor(x => x.UsesPerAccount).InclusiveBetween(1, Voucher.MaxUses).WithMessage($"usesPerAccount must be 1 to {Voucher.MaxUses}.");
    }

    public static VoucherTerms ToTerms(this IVoucherTermsRequest req) => new(
        VoucherCode.From(req.Code),
        req.DiscountPercent is { } percent
            ? VoucherDiscount.OfPercent(percent, req.DiscountLimit is { } limit ? Money.From(limit) : null)
            : VoucherDiscount.OfAmount(Money.From(req.DiscountAmount!.Value)),
        req.MinimumSpend is > 0 and var minimum ? Money.From(minimum) : null,
        req.StartsAt!.Value.ToUniversalTime(),
        req.EndsAt!.Value.ToUniversalTime(),
        req.TotalUses!.Value,
        req.UsesPerAccount ?? 1);
}

/// <summary>A Voucher as its Merchant sees it. <c>Used</c> counts the Checkouts that carry it, except expired ones.</summary>
public sealed record VoucherResponse(
    Guid Id, string Status, string Code, long? DiscountAmount, int? DiscountPercent, long? DiscountLimit, long? MinimumSpend,
    DateTimeOffset StartsAt, DateTimeOffset EndsAt, int TotalUses, int UsesPerAccount, int Used, int Version)
{
    public static VoucherResponse From(Voucher v, int used, DateTimeOffset now) => new(
        v.Id.Value, v.StatusAt(now).ToString(), v.Code.Value, v.Discount.Amount?.Value, v.Discount.Percent, v.Discount.Limit?.Value,
        v.MinimumSpend?.Value, v.StartsAt, v.EndsAt, v.TotalUses, v.UsesPerAccount, used, v.Version);
}

/// <summary>
/// The signed-in Merchant's own Vouchers. Every Merchant Centre read and write goes through <see cref="Vouchers"/>,
/// so another Merchant's Voucher is simply not found (022 FR-014).
/// </summary>
public sealed class MerchantVouchers(BuyingDbContext db, VoucherDesk desk, ICurrentMerchant currentMerchant, TimeProvider timeProvider)
{
    public IQueryable<Voucher> Vouchers => db.Vouchers.Where(v => v.MerchantId == currentMerchant.Id);

    public async Task<IReadOnlyList<VoucherResponse>> ToResponsesAsync(IReadOnlyList<Voucher> vouchers, CancellationToken ct)
    {
        var uses = await desk.UsesAsync(vouchers.Select(v => v.Id).ToList(), null, ct);
        var now = timeProvider.GetUtcNow();
        return vouchers.Select(v => VoucherResponse.From(v, uses.GetValueOrDefault(v.Id).Total, now)).ToList();
    }

    /// <summary>
    /// Changes one Voucher. It holds the lock that placing a Checkout takes, so nobody starts using it between
    /// counting its uses and saving.
    /// </summary>
    /// <param name="version">The version the change was based on; null when it doesn't matter.</param>
    public Task<IResult> ChangeAsync(Guid id, int? version, Action<Voucher, int, DateTimeOffset> change, CancellationToken ct) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async Task<IResult> () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var voucherId = VoucherId.From(id);
            await desk.LockAsync([voucherId], ct);
            var voucher = await Vouchers.SingleOrDefaultAsync(v => v.Id == voucherId, ct);
            if (voucher is null) return TypedResults.NotFound();
            if (version is not null && version != voucher.Version) return Problems.Conflict(Problems.VoucherVersionConflict);

            var used = (await desk.UsesAsync([voucherId], null, ct)).GetValueOrDefault(voucherId).Total;
            change(voucher, used, timeProvider.GetUtcNow());
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException e) when (e.UniqueViolationConstraint() == VoucherIndexes.Code)
            {
                return Problems.Conflict(Problems.VoucherCodeTaken);
            }

            await transaction.CommitAsync(ct);
            return TypedResults.Ok(VoucherResponse.From(voucher, used, timeProvider.GetUtcNow()));
        });
}

/// <summary>A Merchant creates a Voucher (022 FR-001, FR-002).</summary>
public sealed class CreateVoucherEndpoint(
    BuyingDbContext db, ICurrentMerchant currentMerchant, TimeProvider timeProvider, ILogger<CreateVoucherEndpoint> logger)
    : Endpoint<CreateVoucherRequest, VoucherResponse>
{
    public override void Configure()
    {
        Post("/vouchers");
        Group<MerchantCentreGroup>();
        Summary(s =>
        {
            s.Summary = "Create a Voucher";
            s.Responses[400] = "A field is missing or invalid.";
            s.Responses[401] = "Not signed in.";
            s.Responses[403] = "merchant-required: the Account owns no Merchant.";
            s.Responses[409] = "voucher-code-taken: the Merchant has another Voucher with that code.";
            s.Responses[422] = "The Voucher is already over.";
        });
    }

    public override async Task HandleAsync(CreateVoucherRequest req, CancellationToken ct)
    {
        var voucher = Voucher.Create(VoucherId.New(), currentMerchant.Id, req.ToTerms(), timeProvider.GetUtcNow());
        db.Vouchers.Add(voucher);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.UniqueViolationConstraint() == VoucherIndexes.Code)
        {
            await Send.ResultAsync(Problems.Conflict(Problems.VoucherCodeTaken));
            return;
        }

        logger.LogInformation("Voucher {VoucherId} created by Merchant {MerchantId}", voucher.Id, currentMerchant.Id);
        await Send.ResponseAsync(VoucherResponse.From(voucher, 0, timeProvider.GetUtcNow()), StatusCodes.Status201Created, ct);
    }
}

public sealed record ListVouchersRequest(int? Page, int? PageSize);

public sealed class ListVouchersValidator : Validator<ListVouchersRequest>
{
    public ListVouchersValidator()
    {
        RuleFor(x => x.Page).GreaterThanOrEqualTo(1).WithMessage("page must be 1 or more.");
        RuleFor(x => x.PageSize).GreaterThanOrEqualTo(1).WithMessage("pageSize must be 1 or more.");
    }
}

/// <summary>The Merchant's own Vouchers, the newest first, with how often each is used (022 FR-014).</summary>
public sealed class ListVouchersEndpoint(MerchantVouchers vouchers) : Endpoint<ListVouchersRequest, PagedResponse<VoucherResponse>>
{
    public override void Configure()
    {
        Get("/vouchers");
        Group<MerchantCentreGroup>();
        Summary(s =>
        {
            s.Summary = "The Merchant's own Vouchers";
            s.Responses[400] = "page or pageSize below 1.";
            s.Responses[401] = "Not signed in.";
            s.Responses[403] = "merchant-required: the Account owns no Merchant.";
        });
    }

    public override async Task HandleAsync(ListVouchersRequest req, CancellationToken ct)
    {
        var (page, pageSize) = Paging.Normalize(req.Page, req.PageSize);
        var own = vouchers.Vouchers.AsNoTracking();
        var total = await own.CountAsync(ct);
        // A version 7 ID starts with its time.
        var items = await own.OrderByDescending(v => v.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);

        await Send.OkAsync(new PagedResponse<VoucherResponse>(await vouchers.ToResponsesAsync(items, ct), page, pageSize, total), ct);
    }
}

/// <summary>Changes a Voucher: anything while nobody uses it, then only an earlier end or more uses (022 FR-003).</summary>
public sealed class ChangeVoucherEndpoint(MerchantVouchers vouchers) : Endpoint<ChangeVoucherRequest, VoucherResponse>
{
    public override void Configure()
    {
        Put("/vouchers/{id}");
        Group<MerchantCentreGroup>();
        Summary(s =>
        {
            s.Summary = "Change a Voucher";
            s.Responses[400] = "A field is missing or invalid.";
            s.Responses[401] = "Not signed in.";
            s.Responses[403] = "merchant-required: the Account owns no Merchant.";
            s.Responses[404] = "No such Voucher among the Merchant's own.";
            s.Responses[409] = "voucher-code-taken, or voucher-version-conflict when version is stale.";
            s.Responses[422] = "It is used, so only its end and its total uses can change, or it would already be over.";
        });
    }

    public override async Task HandleAsync(ChangeVoucherRequest req, CancellationToken ct) =>
        await Send.ResultAsync(await vouchers.ChangeAsync(req.Id, req.Version, (v, used, now) => v.Change(req.ToTerms(), used, now), ct));
}

public sealed record EndVoucherRequest(Guid Id);

/// <summary>Ends a Voucher now. Placed Checkouts keep it (022 User Story 1, scenario 4).</summary>
public sealed class EndVoucherEndpoint(MerchantVouchers vouchers) : Endpoint<EndVoucherRequest, VoucherResponse>
{
    public override void Configure()
    {
        Post("/vouchers/{id}/end");
        Group<MerchantCentreGroup>();
        Summary(s =>
        {
            s.Summary = "End a Voucher now";
            s.Responses[401] = "Not signed in.";
            s.Responses[403] = "merchant-required: the Account owns no Merchant.";
            s.Responses[404] = "No such Voucher among the Merchant's own.";
        });
    }

    public override async Task HandleAsync(EndVoucherRequest req, CancellationToken ct) =>
        await Send.ResultAsync(await vouchers.ChangeAsync(req.Id, null, (v, _, now) => v.End(now), ct));
}
