using MicroCommerce.Domain.Buying;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MicroCommerce.ApiService.Features.Buying.Data;

public static class VoucherIndexes
{
    public const string Code = "ix_vouchers_merchant_id_code";
}

internal sealed class VoucherConfiguration : IEntityTypeConfiguration<Voucher>
{
    public void Configure(EntityTypeBuilder<Voucher> builder)
    {
        builder.ToTable("vouchers");
        builder.HasKey(v => v.Id);
        builder.Property(v => v.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(v => v.MerchantId).HasColumnName("merchant_id");
        builder.Property(v => v.Code).HasColumnName("code").HasMaxLength(VoucherCode.MaxLength);
        builder.ComplexProperty(v => v.Discount, discount =>
        {
            discount.Property(d => d.Amount).HasColumnName("discount_amount");
            discount.Property(d => d.Percent).HasColumnName("discount_percent");
            discount.Property(d => d.Limit).HasColumnName("discount_limit");
        });
        builder.Property(v => v.MinimumSpend).HasColumnName("minimum_spend");
        builder.Property(v => v.StartsAt).HasColumnName("starts_at");
        builder.Property(v => v.EndsAt).HasColumnName("ends_at");
        builder.Property(v => v.TotalUses).HasColumnName("total_uses");
        builder.Property(v => v.UsesPerAccount).HasColumnName("uses_per_account");
        builder.Property(v => v.Version).HasColumnName("version").IsConcurrencyToken();
        builder.Ignore(v => v.DomainEvents);

        // Codes are kept in upper case, so this ignores letter case (022 FR-002).
        builder.HasIndex(v => new { v.MerchantId, v.Code }).IsUnique().HasDatabaseName(VoucherIndexes.Code);
    }
}
