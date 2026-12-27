using MicroCommerce.Domain.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MicroCommerce.ApiService.Features.Catalog.Data;

internal sealed class ReservationConfiguration : IEntityTypeConfiguration<Reservation>
{
    public void Configure(EntityTypeBuilder<Reservation> builder)
    {
        builder.ToTable("reservations");
        builder.HasKey(r => new { r.CheckoutId, r.VariantId });
        builder.Property(r => r.CheckoutId).HasColumnName("checkout_id").ValueGeneratedNever();
        builder.Property(r => r.VariantId).HasColumnName("variant_id").ValueGeneratedNever();
        builder.Property(r => r.AccountId).HasColumnName("account_id");
        builder.Property(r => r.FlashSaleId).HasColumnName("flash_sale_id");
        builder.Property(r => r.Quantity).HasColumnName("quantity");
        builder.Property(r => r.State).HasColumnName("state").HasConversion<string>().HasMaxLength(16);
        builder.Property(r => r.HoldUntil).HasColumnName("hold_until");

        // Every Availability read sums a Variant's active Reservations; released ones only pile up.
        builder.HasIndex(r => r.VariantId).HasFilter("state = 'Reserved'").HasDatabaseName("ix_reservations_variant_id_reserved");
    }
}
