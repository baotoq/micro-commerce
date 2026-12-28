using MicroCommerce.Domain.Buying;
using MicroCommerce.Domain.SharedKernel;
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
        builder.Property(o => o.PaidAt).HasColumnName("paid_at");
        builder.Property(o => o.DeliveredAt).HasColumnName("delivered_at");
        builder.Property(o => o.ItemsTotal).HasColumnName("items_total");
        builder.Property(o => o.ShippingFee).HasColumnName("shipping_fee");
        builder.Property(o => o.Total).HasColumnName("total");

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
            line.Property(l => l.ProductName).HasColumnName("product_name").HasMaxLength(OrderLine.MaxProductNameLength);
            line.Property(l => l.UnitPrice).HasColumnName("unit_price");
            line.Property(l => l.Quantity).HasColumnName("quantity");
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
