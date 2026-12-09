using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Library;

// The connection string is never used: migration scripts are generated without connecting.
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<LibraryContext>
{
    public LibraryContext CreateDbContext(string[] args) =>
        new(LibraryContext.Configure(new DbContextOptionsBuilder<LibraryContext>().UseSqlServer("Server=localhost;Database=Library;Trusted_Connection=True;TrustServerCertificate=True")), LibraryContext.DefaultStep);
}
