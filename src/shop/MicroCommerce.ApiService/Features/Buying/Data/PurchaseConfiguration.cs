using MicroCommerce.Domain.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MicroCommerce.ApiService.Features.Buying.Data;

/// <summary>
/// An Order whose lines have left the Cart. Checkout asks again when it doesn't know whether the first time worked, and this
/// is how the second time is told apart.
/// </summary>
public sealed record Purchase(OrderId OrderId);

internal sealed class PurchaseConfiguration : IEntityTypeConfiguration<Purchase>
{
    public void Configure(EntityTypeBuilder<Purchase> builder)
    {
        builder.ToTable("purchases");
        builder.HasKey(p => p.OrderId);
        builder.Property(p => p.OrderId).HasColumnName("order_id").ValueGeneratedNever();
    }
}
