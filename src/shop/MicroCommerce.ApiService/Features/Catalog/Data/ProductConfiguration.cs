using MicroCommerce.Domain.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NpgsqlTypes;

namespace MicroCommerce.ApiService.Features.Catalog.Data;

internal sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    /// <summary>The generated full-text column. A shadow property: the domain never sees it.</summary>
    public const string SearchVector = "SearchVector";

    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.ToTable("products");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(p => p.Name).HasColumnName("name").HasMaxLength(Product.MaxNameLength);
        builder.Property(p => p.Description).HasColumnName("description").HasMaxLength(Product.MaxDescriptionLength);
        builder.Property(p => p.CategoryId).HasColumnName("category_id");
        builder.Property(p => p.Price).HasColumnName("price");
        builder.Property(p => p.Stock).HasColumnName("stock");
        builder.Property(p => p.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(16);
        builder.Property(p => p.CreatedAt).HasColumnName("created_at");
        builder.Property(p => p.Version).HasColumnName("version").IsConcurrencyToken();

        builder.Navigation(p => p.Images).HasField("_images").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.OwnsMany(p => p.Images, image =>
        {
            image.ToTable("product_images");
            image.WithOwner().HasForeignKey("product_id");
            image.HasKey("product_id", nameof(ProductImage.Id));
            image.Property(i => i.Id).HasColumnName("id").ValueGeneratedNever();
            image.Property(i => i.Position).HasColumnName("position");
        });

        builder.HasOne<Category>().WithMany().HasForeignKey(p => p.CategoryId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(p => p.CreatedAt).IsDescending().HasDatabaseName("ix_products_created_at");
        builder.HasIndex(p => new { p.Status, p.CreatedAt }).IsDescending(false, true).HasDatabaseName("ix_products_status_created_at");
        builder.HasIndex(p => p.CategoryId).HasDatabaseName("ix_products_category_id");

        builder.Property<NpgsqlTsVector>(SearchVector)
            .HasColumnName("search_vector")
            .IsGeneratedTsVectorColumn("english", [nameof(Product.Name), nameof(Product.Description)]);
        builder.HasIndex(SearchVector).HasMethod("GIN").HasDatabaseName("ix_products_search_vector");
    }
}
