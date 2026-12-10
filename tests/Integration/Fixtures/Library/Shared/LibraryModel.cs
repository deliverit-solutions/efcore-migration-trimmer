// Made-up "library" model for the large-history test (plan 0004, step 5).
//
// The model grows by one change per step. 30 entity types each go through the same ten steps,
// starting at step 10 * i + 1:
//   +0 CreateTable (Id, Name max 100, CreatedAt)     +5 InsertData: three rows
//   +1 AddColumn Notes (max 500)                     +6 AddColumn Count (rows get values)
//   +2 AlterColumn Name (100 -> 150)                 +7 UpdateData: one row renamed
//   +3 AddColumn Code with a unique index            +8 AddColumn Amount (decimal 18,2)
//   +4 AddColumn RefId: FK to the previous entity    +9 RenameColumn Count -> Quantity
//      (the first entity gets an index on Name)
// So 300 steps build 30 tables; any prefix (100, 200 steps) is a smaller history.
// Library.Generator writes one migration per step with EF Core's own migration code
// generator, without a build per migration.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Library;

public sealed class LibraryContext(DbContextOptions<LibraryContext> options, int step) : DbContext(options)
{
    public const int LatestStep = 300;

    public static readonly Type[] EntityTypes =
    [
        typeof(Book), typeof(Author), typeof(Member), typeof(Loan), typeof(Branch), typeof(Shelf),
        typeof(Publisher), typeof(Genre), typeof(Review), typeof(LibraryEvent), typeof(Room), typeof(Reservation),
        typeof(Fine), typeof(Card), typeof(Staff), typeof(Shift), typeof(Vendor), typeof(PurchaseOrder),
        typeof(Invoice), typeof(Payment), typeof(Magazine), typeof(Issue), typeof(Subscription), typeof(Donation),
        typeof(Volunteer), typeof(Course), typeof(Enrollment), typeof(Device), typeof(DeviceLoan), typeof(Note),
    ];

    /// <summary>The step to build: LIBRARY_STEP, or <see cref="LatestStep"/>.</summary>
    public static int DefaultStep =>
        int.TryParse(Environment.GetEnvironmentVariable("LIBRARY_STEP"), out var value) ? value : LatestStep;

    public int Step { get; } = step;

    /// <summary>Options for a step: each step has its own model, cached by step.</summary>
    public static DbContextOptions<LibraryContext> Configure(DbContextOptionsBuilder<LibraryContext> builder) =>
        builder.ReplaceService<IModelCacheKeyFactory, StepModelCacheKeyFactory>().Options;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Ignore<Item>();
        for (var i = 0; i < EntityTypes.Length; i++)
        {
            var type = EntityTypes[i];
            var start = (10 * i) + 1;
            if (Step < start)
            {
                modelBuilder.Ignore(type);
                continue;
            }

            var index = i;
            modelBuilder.Entity(type, b =>
            {
                b.Property<string>(nameof(Item.Name)).HasMaxLength(Step >= start + 2 ? 150 : 100).IsRequired();
                Optional(b, nameof(Item.Notes), start + 1, p => p.HasMaxLength(500));
                if (Step >= start + 3)
                {
                    b.Property<string?>(nameof(Item.Code)).HasMaxLength(20);
                    b.HasIndex(nameof(Item.Code)).IsUnique();
                }
                else
                {
                    b.Ignore(nameof(Item.Code));
                }

                if (index > 0 && Step >= start + 4)
                {
                    b.HasOne(EntityTypes[index - 1]).WithMany().HasForeignKey(nameof(Item.RefId));
                }
                else
                {
                    b.Ignore(nameof(Item.RefId));
                }

                if (index == 0 && Step >= start + 4)
                {
                    b.HasIndex(nameof(Item.Name));
                }

                Optional(b, nameof(Item.Count), start + 6, p => p.HasColumnName(Step >= start + 9 ? "Quantity" : "Count"));
                Optional(b, nameof(Item.Amount), start + 8, p => p.HasPrecision(18, 2));
                if (Step >= start + 5)
                {
                    b.HasData(Seed(type, index, start));
                }
            });
        }
    }

    private void Optional(EntityTypeBuilder b, string property, int from, Action<PropertyBuilder> configure)
    {
        if (Step >= from)
        {
            configure(b.Property(property));
        }
        else
        {
            b.Ignore(property);
        }
    }

    private object[] Seed(Type type, int index, int start) =>
        Enumerable.Range(1, 3).Select(row =>
        {
            var item = (Item)Activator.CreateInstance(type)!;
            item.Id = row;
            item.Name = row == 2 && Step >= start + 7 ? $"{type.Name} {row} (renamed)" : $"{type.Name} {row}";
            item.CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            item.Code = $"{index:00}-{row}";
            item.Count = row * 10;
            item.Amount = row * 1.5m;
            return (object)item;
        }).ToArray();

    private sealed class StepModelCacheKeyFactory : IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime) =>
            (context.GetType(), ((LibraryContext)context).Step, designTime);
    }
}

public abstract class Item
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public string? Notes { get; set; }
    public string? Code { get; set; }
    public int? RefId { get; set; }
    public int Count { get; set; }
    public decimal Amount { get; set; }
}

public sealed class Book : Item;
public sealed class Author : Item;
public sealed class Member : Item;
public sealed class Loan : Item;
public sealed class Branch : Item;
public sealed class Shelf : Item;
public sealed class Publisher : Item;
public sealed class Genre : Item;
public sealed class Review : Item;
public sealed class LibraryEvent : Item;
public sealed class Room : Item;
public sealed class Reservation : Item;
public sealed class Fine : Item;
public sealed class Card : Item;
public sealed class Staff : Item;
public sealed class Shift : Item;
public sealed class Vendor : Item;
public sealed class PurchaseOrder : Item;
public sealed class Invoice : Item;
public sealed class Payment : Item;
public sealed class Magazine : Item;
public sealed class Issue : Item;
public sealed class Subscription : Item;
public sealed class Donation : Item;
public sealed class Volunteer : Item;
public sealed class Course : Item;
public sealed class Enrollment : Item;
public sealed class Device : Item;
public sealed class DeviceLoan : Item;
public sealed class Note : Item;
