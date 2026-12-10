// Made-up "shop" model used by the integration fixtures.
//
// The model grows step by step. FIXTURE_STEP (default: LatestStep) selects which step
// OnModelCreating builds; generate-migrations.sh runs `dotnet ef migrations add StepNN`
// once per step. Each step exercises a scenario from docs/specification.md section 12.
//
//  1  Customer (indexed Name, max 100), Product; custom schema (not SQLite)
//  2  Order (FK to Customer), owned type Customer.ShippingAddress
//  3  InsertData: products
//  4  AlterColumn on the indexed column Customer.Name (100 -> 200); SQLite table rebuild
//  5  TPH: Payment, CardPayment, TransferPayment
//  6  Many-to-many: Product <-> Tag (join table)
//  7  UpdateData / DeleteData on the seeded products
//  8  Sql(): hand-written migrationBuilder.Sql call (patched in by the generator)
//  9  Temporal table: Order (SQL Server only; empty migration elsewhere)
// 10  Drop column Product.Legacy, add Product.Sku with a unique index
// 11  Review (FK to Product)
// 12  AlterColumn Review.Text (max 500 -> 1000)
// 13  Customer.Phone (nullable)
// 14  TPT: Shipment, CourierShipment, PickupShipment (own tables), optional FK to Order, seed rows
// 15  Table splitting: ProductDetail shares the Product table, seed values (UpdateData)
// 16  UpdateData on the TPT table CourierShipment
// 17  RenameColumn: Customer.Email -> EmailAddress
// 18  RenameTable: Review -> ProductReview (with its keys and index)
// 19  AddCheckConstraint on ProductReview.Rating; AddUniqueConstraint (alternate key) on Tag.Name
// 20  CreateSequence billing.OrderNumbers (+ EnsureSchema); AlterDatabase: collation (SQL Server),
//     extension (PostgreSQL). Empty on SQLite, which has no sequences.
// 21  AlterSequence (increment) and RestartSequence (start value); empty on SQLite
// 22  RenameSequence: billing.OrderNumbers -> shop.OrderNumbers, and DropSchema billing (patched
//     in by the generator: EF Core never emits DropSchema); empty on SQLite
// 23  DropCheckConstraint, DropUniqueConstraint, DropSequence
// 24  Customer.LoyaltyPoints (AddColumn, not null with a default)
// 25  Index on Order.CreatedAt
// 26  Product.Description (nullable)
// 27  Comments: table comment on Customer (AlterTable), Customer.Notes with a column comment
//     (AddColumn with a comment rebuilds the table on SQLite)
// 28  Computed column Product.PriceWithTax; default value SQL on Order.CreatedAt
// 29  Complex property Customer.BillingAddress
// 30  Primitive collection Product.Keywords
// 31  JSON column: owned collection Order.Lines stored as JSON
// 32  Keyless entity ProductSummary mapped to a view (no operations)
// 33  TPC: Coupon, PercentCoupon, FixedCoupon (own tables, no shared key generation)
// 34  Entity splitting: Supplier with its contact columns in SupplierContact
// 35  Trigger declared on Product (metadata only, no operations)
// 36  Provider index and key options. SQL Server: included columns, non-clustered key, fill
//     factor, sparse column. PostgreSQL: GIN index method, included columns, NULLS NOT
//     DISTINCT. Empty on SQLite.
// 37  Warehouse, keys from a HiLo sequence (SQL Server and PostgreSQL). A HiLo key on an
//     existing identity column cannot be generated on SQL Server: AlterColumn throws
//     "To change the IDENTITY property of a column, the column needs to be dropped and recreated".
// 38  Order.Status: a PostgreSQL enum type (int elsewhere); memory-optimized table AuditEntry
//     (SQL Server only)
// 39  Supplier.Rating
// 40  Index on Supplier.Name
// 41  Product.Description 500 -> 800; steps 39-41 keep 24-38 out of the newest three

using Microsoft.EntityFrameworkCore;

namespace Shop;

public sealed class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public const int LatestStep = 41;

    public static int Step =>
        int.TryParse(Environment.GetEnvironmentVariable("FIXTURE_STEP"), out var step) ? step : LatestStep;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var step = Step;

#if !FIXTURE_SQLITE
        modelBuilder.HasDefaultSchema("shop");

        // SQLite has no sequences: SqliteMigrationsSqlGenerator throws SequencesNotSupported.
        if (step is >= 20 and < 23)
        {
            var sequence = step >= 22
                ? modelBuilder.HasSequence<int>("OrderNumbers")
                : modelBuilder.HasSequence<int>("OrderNumbers", "billing");
            sequence.StartsAt(step >= 21 ? 5000 : 1000).IncrementsBy(step >= 21 ? 5 : 1);
        }
#endif

        if (step >= 20)
        {
#if FIXTURE_SQLSERVER
            modelBuilder.UseCollation("Latin1_General_100_CI_AS");
#elif FIXTURE_NPGSQL
            modelBuilder.HasPostgresExtension("citext");
#endif
        }

        modelBuilder.Entity<Customer>(b =>
        {
            b.Property(c => c.Name).HasMaxLength(step >= 4 ? 200 : 100).IsRequired();
            b.HasIndex(c => c.Name);
            b.Property(c => c.Email).HasMaxLength(200);
            if (step >= 17)
            {
                b.Property(c => c.Email).HasColumnName("EmailAddress");
            }

            if (step >= 2)
            {
                b.OwnsOne(c => c.ShippingAddress, a =>
                {
                    a.Property(x => x.Street).HasMaxLength(200);
                    a.Property(x => x.City).HasMaxLength(100);
                });
                b.HasMany(c => c.Orders).WithOne(o => o.Customer).HasForeignKey(o => o.CustomerId);
            }
            else
            {
                b.Ignore(c => c.ShippingAddress);
                b.Ignore(c => c.Orders);
            }

            if (step >= 13)
            {
                b.Property(c => c.Phone).HasMaxLength(30);
            }
            else
            {
                b.Ignore(c => c.Phone);
            }

            if (step < 24)
            {
                b.Ignore(c => c.LoyaltyPoints);
            }

            if (step >= 27)
            {
                b.ToTable(t => t.HasComment("Shop customers"));
                b.Property(c => c.Notes).HasMaxLength(400).HasComment("Free text from the support team");
#if FIXTURE_SQLSERVER
                if (step >= 36)
                {
                    b.Property(c => c.Notes).IsSparse();
                }
#endif
            }
            else
            {
                b.Ignore(c => c.Notes);
            }

            if (step >= 29)
            {
                b.ComplexProperty(c => c.BillingAddress, a =>
                {
                    a.Property(x => x.Street).HasMaxLength(200);
                    a.Property(x => x.City).HasMaxLength(100);
                });
            }
            else
            {
                b.Ignore(c => c.BillingAddress);
            }

#if FIXTURE_SQLSERVER
            if (step >= 36)
            {
                b.HasIndex(c => c.Name).HasFillFactor(80);
            }
#endif
        });

        modelBuilder.Entity<Product>(b =>
        {
            b.Property(p => p.Name).HasMaxLength(100).IsRequired();
            b.Property(p => p.Price).HasPrecision(18, 2);

            if (step >= 10)
            {
                b.Ignore(p => p.Legacy);
                b.Property(p => p.Sku).HasMaxLength(40);
                b.HasIndex(p => p.Sku).IsUnique();
            }
            else
            {
                b.Property(p => p.Legacy).HasMaxLength(50);
                b.Ignore(p => p.Sku);
            }

            if (step >= 6)
            {
                b.HasMany(p => p.Tags).WithMany(t => t.Products);
            }
            else
            {
                b.Ignore(p => p.Tags);
            }

            if (step >= 11)
            {
                b.HasMany(p => p.Reviews).WithOne(r => r.Product).HasForeignKey(r => r.ProductId);
            }
            else
            {
                b.Ignore(p => p.Reviews);
            }

            if (step >= 15)
            {
                b.HasOne(p => p.Detail).WithOne().HasForeignKey<ProductDetail>(d => d.Id);
            }
            else
            {
                b.Ignore(p => p.Detail);
            }

            if (step >= 26)
            {
                b.Property(p => p.Description).HasMaxLength(step >= 41 ? 800 : 500);
            }
            else
            {
                b.Ignore(p => p.Description);
            }

            if (step >= 28)
            {
#if FIXTURE_SQLSERVER
                b.Property(p => p.PriceWithTax).HasComputedColumnSql("[Price] * 1.23");
#elif FIXTURE_NPGSQL
                b.Property(p => p.PriceWithTax).HasComputedColumnSql("\"Price\" * 1.23", stored: true);
#else
                b.Property(p => p.PriceWithTax).HasComputedColumnSql("\"Price\" * 1.23");
#endif
                b.Property(p => p.PriceWithTax).HasPrecision(18, 2);
            }
            else
            {
                b.Ignore(p => p.PriceWithTax);
            }

            if (step >= 30)
            {
                b.PrimitiveCollection(p => p.Keywords);
#if FIXTURE_NPGSQL
                if (step >= 36)
                {
                    b.HasIndex(p => p.Keywords).HasMethod("gin");
                }
#endif
            }
            else
            {
                b.Ignore(p => p.Keywords);
            }

            if (step >= 35)
            {
                b.ToTable(t => t.HasTrigger("TR_Product_Audit"));
            }

#if FIXTURE_NPGSQL
            if (step >= 36)
            {
                b.HasIndex(p => p.Sku).IsUnique().AreNullsDistinct(false);
            }
#endif

            if (step >= 7)
            {
                b.HasData(
                    new Product { Id = 1, Name = "Pen", Price = 2.00m },
                    new Product { Id = 2, Name = "Pencil", Price = 0.50m });
            }
            else if (step >= 3)
            {
                b.HasData(
                    new Product { Id = 1, Name = "Pen", Price = 1.50m },
                    new Product { Id = 2, Name = "Pencil", Price = 0.50m },
                    new Product { Id = 3, Name = "Eraser", Price = 0.30m });
            }
        });

        if (step >= 2)
        {
            modelBuilder.Entity<Order>(b =>
            {
#if FIXTURE_SQLSERVER
                if (step >= 9)
                {
                    b.ToTable(t => t.IsTemporal());
                }
#endif
                if (step >= 25)
                {
                    b.HasIndex(o => o.CreatedAt);
                }

                if (step >= 28)
                {
                    b.Property(o => o.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");
                }

                if (step >= 31)
                {
                    b.OwnsMany(o => o.Lines, l => l.ToJson());
                }
                else
                {
                    b.Ignore(o => o.Lines);
                }

                if (step < 38)
                {
                    b.Ignore(o => o.Status);
                }

#if !FIXTURE_SQLITE
                if (step >= 36)
                {
                    b.HasIndex(o => o.CustomerId).IncludeProperties(o => o.CreatedAt);
                }
#endif

                if (step >= 5)
                {
                    b.HasMany(o => o.Payments).WithOne(p => p.Order).HasForeignKey(p => p.OrderId);
                }
                else
                {
                    b.Ignore(o => o.Payments);
                }
            });
        }
        else
        {
            modelBuilder.Ignore<Order>();
        }

        if (step >= 5)
        {
            modelBuilder.Entity<Payment>(b =>
            {
                b.Property(p => p.Amount).HasPrecision(18, 2);
                b.HasDiscriminator<string>("Kind")
                    .HasValue<CardPayment>("card")
                    .HasValue<TransferPayment>("transfer");
            });
            modelBuilder.Entity<CardPayment>().Property(p => p.Last4).HasMaxLength(4);
            modelBuilder.Entity<TransferPayment>().Property(p => p.Iban).HasMaxLength(34);
        }
        else
        {
            modelBuilder.Ignore<Payment>();
            modelBuilder.Ignore<CardPayment>();
            modelBuilder.Ignore<TransferPayment>();
        }

        if (step >= 6)
        {
            modelBuilder.Entity<Tag>(b =>
            {
                b.Property(t => t.Name).HasMaxLength(50).IsRequired();
                if (step is >= 19 and < 23)
                {
                    b.HasAlternateKey(t => t.Name);
                }
#if FIXTURE_SQLSERVER
                if (step >= 36)
                {
                    b.HasKey(t => t.Id).IsClustered(false);
                }
#endif
            });
        }
        else
        {
            modelBuilder.Ignore<Tag>();
        }

        if (step >= 11)
        {
            modelBuilder.Entity<Review>(b =>
            {
                b.Property(r => r.Text).HasMaxLength(step >= 12 ? 1000 : 500);
                if (step >= 18)
                {
                    b.ToTable("ProductReview");
                }

                if (step is >= 19 and < 23)
                {
                    // Double quotes delimit the identifier on SQL Server, SQLite and PostgreSQL.
                    b.ToTable(t => t.HasCheckConstraint("CK_ProductReview_Rating", "\"Rating\" BETWEEN 1 AND 5"));
                }
            });
        }
        else
        {
            modelBuilder.Ignore<Review>();
        }

        if (step >= 14)
        {
            modelBuilder.Entity<Shipment>(b =>
            {
                b.UseTptMappingStrategy();
                b.HasOne(s => s.Order).WithMany().HasForeignKey(s => s.OrderId);
            });
            modelBuilder.Entity<CourierShipment>(b =>
            {
                b.Property(s => s.Courier).HasMaxLength(50);
                b.HasData(new CourierShipment { Id = 1, Courier = step >= 16 ? "Swift" : "Rapid" });
            });
            modelBuilder.Entity<PickupShipment>(b =>
            {
                b.Property(s => s.PickupPoint).HasMaxLength(100);
                b.HasData(new PickupShipment { Id = 2, PickupPoint = "Corner kiosk" });
            });
        }
        else
        {
            modelBuilder.Ignore<Shipment>();
            modelBuilder.Ignore<CourierShipment>();
            modelBuilder.Ignore<PickupShipment>();
        }

        if (step >= 15)
        {
            modelBuilder.Entity<ProductDetail>(b =>
            {
                b.ToTable("Product");
                b.Property(d => d.Color).HasMaxLength(30);
                b.HasData(new ProductDetail { Id = 1, Color = "Blue", WeightGrams = 12 });
            });
        }
        else
        {
            modelBuilder.Ignore<ProductDetail>();
        }

        if (step >= 32)
        {
            modelBuilder.Entity<ProductSummary>(b =>
            {
                b.HasNoKey();
                b.ToView("ProductSummary");
                b.Property(s => s.Name).HasMaxLength(100);
            });
        }
        else
        {
            modelBuilder.Ignore<ProductSummary>();
        }

        if (step >= 33)
        {
            modelBuilder.Entity<Coupon>(b =>
            {
                b.UseTpcMappingStrategy();
                b.Property(c => c.Id).ValueGeneratedNever();
                b.Property(c => c.Code).HasMaxLength(20).IsRequired();
            });
            modelBuilder.Entity<PercentCoupon>().Property(c => c.Percent).HasPrecision(5, 2);
            modelBuilder.Entity<FixedCoupon>().Property(c => c.Amount).HasPrecision(18, 2);
        }
        else
        {
            modelBuilder.Ignore<Coupon>();
            modelBuilder.Ignore<PercentCoupon>();
            modelBuilder.Ignore<FixedCoupon>();
        }

        if (step >= 34)
        {
            modelBuilder.Entity<Supplier>(b =>
            {
                b.Property(s => s.Name).HasMaxLength(100).IsRequired();
                b.Property(s => s.Phone).HasMaxLength(30);
                b.Property(s => s.Email).HasMaxLength(200);
                b.SplitToTable("SupplierContact", t =>
                {
                    t.Property(s => s.Phone);
                    t.Property(s => s.Email);
                });
                if (step < 39)
                {
                    b.Ignore(s => s.Rating);
                }

                if (step >= 40)
                {
                    b.HasIndex(s => s.Name);
                }
            });
        }
        else
        {
            modelBuilder.Ignore<Supplier>();
        }

        if (step >= 37)
        {
            modelBuilder.Entity<Warehouse>(b =>
            {
                b.Property(w => w.Name).HasMaxLength(100).IsRequired();
#if !FIXTURE_SQLITE
                b.Property(w => w.Id).UseHiLo("WarehouseHiLo");
#endif
            });
        }
        else
        {
            modelBuilder.Ignore<Warehouse>();
        }

#if FIXTURE_SQLSERVER
        if (step >= 38)
        {
            modelBuilder.Entity<AuditEntry>(b =>
            {
                b.ToTable(t => t.IsMemoryOptimized());
                b.Property(a => a.Message).HasMaxLength(200);
            });
        }
        else
        {
            modelBuilder.Ignore<AuditEntry>();
        }
#else
        modelBuilder.Ignore<AuditEntry>();
#endif
    }
}

public sealed class Customer
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public int LoyaltyPoints { get; set; }
    public string? Notes { get; set; }
    public Address? ShippingAddress { get; set; }
    public PostalAddress BillingAddress { get; set; } = new();
    public List<Order> Orders { get; } = [];
}

public sealed class Address
{
    public string? Street { get; set; }
    public string? City { get; set; }
}

public sealed class PostalAddress
{
    public string? Street { get; set; }
    public string? City { get; set; }
}

public sealed class Product
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public decimal Price { get; set; }
    public string? Legacy { get; set; }
    public string? Sku { get; set; }
    public string? Description { get; set; }
    public decimal PriceWithTax { get; set; }
    public List<string> Keywords { get; set; } = [];
    public List<Tag> Tags { get; } = [];
    public List<Review> Reviews { get; } = [];
    public ProductDetail? Detail { get; set; }
}

public sealed class ProductDetail
{
    public int Id { get; set; }
    public string? Color { get; set; }
    public int? WeightGrams { get; set; }
}

public abstract class Shipment
{
    public int Id { get; set; }
    public int? OrderId { get; set; }
    public Order? Order { get; set; }
}

public sealed class CourierShipment : Shipment
{
    public string? Courier { get; set; }
}

public sealed class PickupShipment : Shipment
{
    public string? PickupPoint { get; set; }
}

public sealed class Order
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public DateTime CreatedAt { get; set; }
    public OrderStatus Status { get; set; }
    public List<OrderLine> Lines { get; } = [];
    public List<Payment> Payments { get; } = [];
}

public enum OrderStatus
{
    New,
    Paid,
    Shipped,
}

public sealed class OrderLine
{
    public string Sku { get; set; } = "";
    public int Quantity { get; set; }
}

public abstract class Payment
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public Order? Order { get; set; }
    public decimal Amount { get; set; }
}

public sealed class CardPayment : Payment
{
    public string? Last4 { get; set; }
}

public sealed class TransferPayment : Payment
{
    public string? Iban { get; set; }
}

public sealed class Tag
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public List<Product> Products { get; } = [];
}

public sealed class Review
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public Product? Product { get; set; }
    public int Rating { get; set; }
    public string? Text { get; set; }
}

public sealed class ProductSummary
{
    public string Name { get; set; } = "";
    public int ReviewCount { get; set; }
}

public abstract class Coupon
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
}

public sealed class PercentCoupon : Coupon
{
    public decimal Percent { get; set; }
}

public sealed class FixedCoupon : Coupon
{
    public decimal Amount { get; set; }
}

public sealed class Supplier
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public int Rating { get; set; }
}

public sealed class AuditEntry
{
    public int Id { get; set; }
    public string Message { get; set; } = "";
}

public sealed class Warehouse
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}
