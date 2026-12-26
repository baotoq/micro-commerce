using MicroCommerce.Domain.Buying;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MicroCommerce.ApiService.Features.Buying.Data;

internal sealed class CartConfiguration : IEntityTypeConfiguration<Cart>
{
    public void Configure(EntityTypeBuilder<Cart> builder)
    {
        builder.ToTable("carts");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).HasColumnName("account_id").ValueGeneratedNever();
        builder.Property(c => c.Version).HasColumnName("version").IsConcurrencyToken();
        builder.Ignore(c => c.DomainEvents);

        builder.Navigation(c => c.Lines).HasField("_lines").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.OwnsMany(c => c.Lines, line =>
        {
            line.ToTable("cart_lines");
            line.WithOwner().HasForeignKey("account_id");
            line.HasKey("account_id", nameof(CartLine.VariantId));
            line.Property(l => l.VariantId).HasColumnName("variant_id").ValueGeneratedNever();
            line.Property(l => l.Quantity).HasColumnName("quantity");
            line.Property(l => l.Position).HasColumnName("position");
        });
    }
}
