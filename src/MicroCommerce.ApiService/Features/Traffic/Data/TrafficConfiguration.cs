using MicroCommerce.Domain.Traffic;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MicroCommerce.ApiService.Features.Traffic.Data;

// ClickHouse sorts its copy of a table by the primary key, so each key starts with what the figures
// filter on (029 research R4).

internal sealed class ProductViewConfiguration : IEntityTypeConfiguration<ProductView>
{
    public const string Table = "product_views";

    public void Configure(EntityTypeBuilder<ProductView> builder)
    {
        builder.ToTable(Table);
        builder.HasKey(v => new { v.MerchantId, v.ViewedAt, v.Id });
        builder.Property(v => v.MerchantId).HasColumnName("merchant_id").ValueGeneratedNever();
        builder.Property(v => v.ViewedAt).HasColumnName("viewed_at").ValueGeneratedNever();
        builder.Property(v => v.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(v => v.ProductId).HasColumnName("product_id");
        builder.Property(v => v.SearchKeyword).HasColumnName("search_keyword").HasMaxLength(SearchKeyword.MaxLength);
        builder.Ignore(v => v.DomainEvents);
    }
}

internal sealed class ProductSearchConfiguration : IEntityTypeConfiguration<ProductSearch>
{
    public const string Table = "product_searches";

    public void Configure(EntityTypeBuilder<ProductSearch> builder)
    {
        builder.ToTable(Table);
        builder.HasKey(s => new { s.SearchedAt, s.Id });
        builder.Property(s => s.SearchedAt).HasColumnName("searched_at").ValueGeneratedNever();
        builder.Property(s => s.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(s => s.Keyword).HasColumnName("keyword").HasMaxLength(SearchKeyword.MaxLength);
        builder.Ignore(s => s.DomainEvents);
    }
}
