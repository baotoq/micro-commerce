using MicroCommerce.Domain.Buying;
using MicroCommerce.Domain.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MicroCommerce.ApiService.Features.Buying.Data;

/// <summary>Index names the handlers map a unique violation (23505) back from.</summary>
public static class CheckoutIndexes
{
    public const string OneOpenPerAccount = "ix_checkouts_account_id_open";
}

internal sealed class CheckoutConfiguration : IEntityTypeConfiguration<Checkout>
{
    public void Configure(EntityTypeBuilder<Checkout> builder)
    {
        builder.ToTable("checkouts");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(c => c.AccountId).HasColumnName("account_id");
        builder.Property(c => c.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
        builder.Property(c => c.Version).HasColumnName("version").IsConcurrencyToken();
        builder.Property(c => c.PlacedAt).HasColumnName("placed_at");
        builder.Property(c => c.ExpiresAt).HasColumnName("expires_at");
        builder.Property(c => c.ItemsTotal).HasColumnName("items_total");
        builder.Property(c => c.DiscountTotal).HasColumnName("discount_total");
        builder.Property(c => c.ShippingTotal).HasColumnName("shipping_total");
        builder.Property(c => c.Total).HasColumnName("total");
        builder.Ignore(c => c.DomainEvents);
        builder.Ignore(c => c.PaidAt);

        builder.OwnsOne(c => c.DeliveryAddress, address =>
        {
            address.Property(a => a.RecipientName).HasColumnName("delivery_recipient_name").HasMaxLength(DeliveryAddress.MaxRecipientNameLength);
            address.Property(a => a.Phone).HasColumnName("delivery_phone").HasMaxLength(DeliveryAddress.MaxPhoneLength);
            address.Property(a => a.Street).HasColumnName("delivery_street").HasMaxLength(DeliveryAddress.MaxStreetLength);
            address.Property(a => a.Ward).HasColumnName("delivery_ward").HasMaxLength(DeliveryAddress.MaxWardLength);
            address.Property(a => a.Province).HasColumnName("delivery_province").HasMaxLength(50);
        });
        builder.Navigation(c => c.DeliveryAddress).IsRequired();

        builder.Navigation(c => c.Merchants).HasField("_merchants").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.OwnsMany(c => c.Merchants, merchant =>
        {
            merchant.ToTable("checkout_merchants");
            merchant.WithOwner().HasForeignKey("checkout_id");
            merchant.HasKey("checkout_id", nameof(CheckoutMerchant.MerchantId));
            merchant.Property(m => m.MerchantId).HasColumnName("merchant_id").ValueGeneratedNever();
            merchant.Property(m => m.ShopName).HasColumnName("shop_name").HasMaxLength(50);
            merchant.Property(m => m.Subtotal).HasColumnName("subtotal");
            merchant.Property(m => m.ShippingFee).HasColumnName("shipping_fee");
            merchant.Property(m => m.Discount).HasColumnName("discount");
            merchant.Property(m => m.VoucherId).HasColumnName("voucher_id");
            merchant.Property(m => m.VoucherCode).HasColumnName("voucher_code").HasMaxLength(VoucherCode.MaxLength);
            merchant.HasOne<Voucher>().WithMany().HasForeignKey(m => m.VoucherId).OnDelete(DeleteBehavior.Restrict);
            merchant.HasIndex(m => m.VoucherId).HasDatabaseName("ix_checkout_merchants_voucher_id");
        });

        builder.Navigation(c => c.Lines).HasField("_lines").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.OwnsMany(c => c.Lines, line =>
        {
            line.ToTable("order_lines");
            line.WithOwner().HasForeignKey("checkout_id");
            line.HasKey("checkout_id", nameof(OrderLine.VariantId));
            line.Property(l => l.VariantId).HasColumnName("variant_id").ValueGeneratedNever();
            line.Property(l => l.MerchantId).HasColumnName("merchant_id");
            line.Property(l => l.ProductId).HasColumnName("product_id");
            line.Property(l => l.ProductName).HasColumnName("product_name").HasMaxLength(Product.MaxNameLength);
            line.Property(l => l.OptionValues).HasColumnName("option_values");
            line.Property(l => l.UnitPrice).HasColumnName("unit_price");
            line.Property(l => l.Quantity).HasColumnName("quantity");
        });

        builder.Navigation(c => c.Attempts).HasField("_attempts").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.OwnsMany(c => c.Attempts, attempt =>
        {
            attempt.ToTable("payment_attempts");
            attempt.WithOwner().HasForeignKey("checkout_id");
            attempt.HasKey(a => a.Id);
            attempt.Property(a => a.Id).HasColumnName("id").ValueGeneratedNever();
            attempt.Property(a => a.StartedAt).HasColumnName("started_at");
            attempt.Property(a => a.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
            attempt.Property(a => a.ReceivedAmount).HasColumnName("received_amount");
            attempt.Property(a => a.ReceivedAt).HasColumnName("received_at");
        });

        builder.Navigation(c => c.Refunds).HasField("_refunds").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.OwnsMany(c => c.Refunds, refund =>
        {
            refund.ToTable("refunds");
            refund.WithOwner().HasForeignKey("checkout_id");
            refund.HasKey(r => r.Id);
            refund.Property(r => r.Id).HasColumnName("id").ValueGeneratedNever();
            refund.Property(r => r.AttemptId).HasColumnName("attempt_id");
            refund.Property(r => r.Amount).HasColumnName("amount");
            refund.Property(r => r.Cause).HasColumnName("cause").HasConversion<string>().HasMaxLength(20);
            refund.Property(r => r.RequestedAt).HasColumnName("requested_at");
            refund.Property(r => r.CompletedAt).HasColumnName("completed_at");
            // The database's own guard against paying an attempt back twice.
            refund.HasIndex(r => r.AttemptId).IsUnique().HasDatabaseName("ix_refunds_attempt_id");
            refund.HasIndex(r => r.RequestedAt).IsDescending().HasDatabaseName("ix_refunds_requested_at");
        });

        // One Checkout awaiting payment per Account, whatever races (008 plan R5).
        builder.HasIndex(c => c.AccountId).IsUnique()
            .HasFilter("status = 'AwaitingPayment'")
            .HasDatabaseName(CheckoutIndexes.OneOpenPerAccount);
        builder.HasIndex(c => new { c.AccountId, c.PlacedAt }).IsDescending(false, true)
            .HasDatabaseName("ix_checkouts_account_id_placed_at");
    }
}
