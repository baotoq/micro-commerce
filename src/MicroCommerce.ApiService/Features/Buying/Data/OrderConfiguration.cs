using MicroCommerce.Domain.Buying;
using MicroCommerce.Domain.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MicroCommerce.ApiService.Features.Buying.Data;

/// <summary>Index names the handlers map a unique violation (23505) back from.</summary>
public static class OrderIndexes
{
    public const string OneOpenPerAccount = "ix_orders_account_id_open";
}

internal sealed class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> builder)
    {
        builder.ToTable("orders");
        builder.HasKey(o => o.Id);
        builder.Property(o => o.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(o => o.AccountId).HasColumnName("account_id");
        builder.Property(o => o.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
        builder.Property(o => o.Version).HasColumnName("version").IsConcurrencyToken();
        builder.Property(o => o.PlacedAt).HasColumnName("placed_at");
        builder.Property(o => o.ExpiresAt).HasColumnName("expires_at");
        builder.Property(o => o.DeliveredAt).HasColumnName("delivered_at");
        builder.Property(o => o.ItemsTotal).HasColumnName("items_total");
        builder.Property(o => o.ShippingFee).HasColumnName("shipping_fee");
        builder.Property(o => o.Total).HasColumnName("total");
        builder.Ignore(o => o.PaidAt);

        builder.OwnsOne(o => o.DeliveryAddress, address =>
        {
            address.Property(a => a.RecipientName).HasColumnName("delivery_recipient_name").HasMaxLength(DeliveryAddress.MaxRecipientNameLength);
            address.Property(a => a.Phone).HasColumnName("delivery_phone").HasMaxLength(DeliveryAddress.MaxPhoneLength);
            address.Property(a => a.Street).HasColumnName("delivery_street").HasMaxLength(DeliveryAddress.MaxStreetLength);
            address.Property(a => a.Ward).HasColumnName("delivery_ward").HasMaxLength(DeliveryAddress.MaxWardLength);
            address.Property(a => a.Province).HasColumnName("delivery_province").HasMaxLength(50);
        });
        builder.Navigation(o => o.DeliveryAddress).IsRequired();

        builder.Navigation(o => o.Lines).HasField("_lines").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.OwnsMany(o => o.Lines, line =>
        {
            line.ToTable("order_lines");
            line.WithOwner().HasForeignKey("order_id");
            line.HasKey("order_id", nameof(OrderLine.ProductId));
            line.Property(l => l.ProductId).HasColumnName("product_id").ValueGeneratedNever();
            line.Property(l => l.ProductName).HasColumnName("product_name").HasMaxLength(Product.MaxNameLength);
            line.Property(l => l.UnitPrice).HasColumnName("unit_price");
            line.Property(l => l.Quantity).HasColumnName("quantity");
        });

        builder.Navigation(o => o.Attempts).HasField("_attempts").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.OwnsMany(o => o.Attempts, attempt =>
        {
            attempt.ToTable("payment_attempts");
            attempt.WithOwner().HasForeignKey("order_id");
            attempt.HasKey(a => a.Id);
            attempt.Property(a => a.Id).HasColumnName("id").ValueGeneratedNever();
            attempt.Property(a => a.StartedAt).HasColumnName("started_at");
            attempt.Property(a => a.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
            attempt.Property(a => a.ReceivedAmount).HasColumnName("received_amount");
            attempt.Property(a => a.ReceivedAt).HasColumnName("received_at");
        });

        builder.Navigation(o => o.Refunds).HasField("_refunds").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.OwnsMany(o => o.Refunds, refund =>
        {
            refund.ToTable("refunds");
            refund.WithOwner().HasForeignKey("order_id");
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

        // One Order awaiting payment per Account, whatever races.
        builder.HasIndex(o => o.AccountId).IsUnique()
            .HasFilter("status = 'AwaitingPayment'")
            .HasDatabaseName(OrderIndexes.OneOpenPerAccount);
        builder.HasIndex(o => new { o.AccountId, o.PlacedAt }).IsDescending(false, true)
            .HasDatabaseName("ix_orders_account_id_placed_at");
        builder.HasIndex(o => o.PlacedAt).IsDescending().HasDatabaseName("ix_orders_placed_at");
    }
}
