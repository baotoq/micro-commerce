using MicroCommerce.Inventory.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MicroCommerce.Inventory.Data;

internal sealed class StockItemConfiguration : IEntityTypeConfiguration<StockItem>
{
    public void Configure(EntityTypeBuilder<StockItem> builder)
    {
        builder.ToTable("stock_items");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).HasColumnName("product_id").ValueGeneratedNever();
        builder.Property(s => s.Stock).HasColumnName("stock");
        builder.Property(s => s.Version).HasColumnName("version").IsConcurrencyToken();
    }
}
