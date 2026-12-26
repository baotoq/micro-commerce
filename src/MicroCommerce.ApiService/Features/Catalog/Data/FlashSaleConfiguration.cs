using MicroCommerce.Domain.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MicroCommerce.ApiService.Features.Catalog.Data;

internal sealed class FlashSaleConfiguration : IEntityTypeConfiguration<FlashSale>
{
    public void Configure(EntityTypeBuilder<FlashSale> builder)
    {
        builder.ToTable("flash_sales");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(s => s.MerchantId).HasColumnName("merchant_id");
        builder.Property(s => s.StartsAt).HasColumnName("starts_at");
        builder.Property(s => s.EndsAt).HasColumnName("ends_at");
        builder.Property(s => s.LimitPerAccount).HasColumnName("limit_per_account");
        builder.HasIndex(s => new { s.MerchantId, s.StartsAt }).HasDatabaseName("ix_flash_sales_merchant_id_starts_at");

        builder.OwnsMany(s => s.Offers, offer =>
        {
            offer.ToTable("flash_sale_offers");
            offer.WithOwner().HasForeignKey("flash_sale_id");
            offer.HasKey("flash_sale_id", nameof(FlashSaleOffer.VariantId));
            // No foreign key: a Merchant can edit a Variant away while its Flash Sale runs.
            offer.Property(o => o.VariantId).HasColumnName("variant_id").ValueGeneratedNever();
            offer.Property(o => o.Price).HasColumnName("price");
            offer.Property(o => o.Units).HasColumnName("units");
            offer.HasIndex(o => o.VariantId).HasDatabaseName("ix_flash_sale_offers_variant_id");
        });
        builder.Navigation(s => s.Offers).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
