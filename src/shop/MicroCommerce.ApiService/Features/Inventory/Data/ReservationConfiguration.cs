using MicroCommerce.Domain.Inventory;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MicroCommerce.ApiService.Features.Inventory.Data;

internal sealed class ReservationConfiguration : IEntityTypeConfiguration<Reservation>
{
    public void Configure(EntityTypeBuilder<Reservation> builder)
    {
        builder.ToTable("reservations");
        builder.HasKey(r => new { r.OrderId, r.ProductId });
        builder.Property(r => r.OrderId).HasColumnName("order_id").ValueGeneratedNever();
        builder.Property(r => r.ProductId).HasColumnName("product_id").ValueGeneratedNever();
        builder.Property(r => r.Quantity).HasColumnName("quantity");
        builder.Property(r => r.State).HasColumnName("state").HasConversion<string>().HasMaxLength(16);
        builder.Property(r => r.HoldUntil).HasColumnName("hold_until");

        // Every Availability read sums a Product's active Reservations; ended ones only pile up.
        builder.HasIndex(r => r.ProductId).HasFilter("state = 'Reserved'").HasDatabaseName("ix_reservations_product_id_reserved");
    }
}
