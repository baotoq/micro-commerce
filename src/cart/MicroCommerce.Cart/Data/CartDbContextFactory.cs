using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MicroCommerce.Carts.Data;

/// <summary>Used by <c>dotnet ef</c> at design time, when nobody has told it where the database is.</summary>
public class CartDbContextFactory : IDesignTimeDbContextFactory<CartDbContext>
{
    public CartDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<CartDbContext>().UseNpgsql("Host=localhost;Database=cart-db").Options);
}
