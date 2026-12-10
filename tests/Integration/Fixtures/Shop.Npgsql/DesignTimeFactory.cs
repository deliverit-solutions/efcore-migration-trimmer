using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Shop;

// The connection string is never used: migration scripts are generated without connecting.
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<ShopContext>
{
    public ShopContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<ShopContext>()
            .UseNpgsql("Host=localhost;Database=shop", o =>
            {
                if (ShopContext.Step >= 38)
                {
                    o.MapEnum<OrderStatus>("order_status");
                }
            })
            .Options);
}
