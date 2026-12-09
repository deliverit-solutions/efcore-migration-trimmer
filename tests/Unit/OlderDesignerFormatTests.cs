using MigrationTrimmer.Designers;
using MigrationTrimmer.Sql;
using MigrationTrimmer.Tests;

namespace MigrationTrimmer.UnitTests;

/// <summary>
/// Histories span EF Core versions: the trimmers must treat a Designer file written by an older
/// `dotnet ef` like the same file written by EF Core 11. Trimming a converted file must give the
/// converted result of trimming the EF Core 11 file.
/// </summary>
public sealed class OlderDesignerFormatTests
{
    public static TheoryData<string> Formats => ["6-10", "5", "3.1"];

    private static string Convert(string format, string ef11) => format switch
    {
        "6-10" => DesignerFormats.Ef6To10(ef11),
        "5" => DesignerFormats.Ef5(ef11),
        "3.1" => DesignerFormats.Ef3(ef11),
        _ => throw new ArgumentOutOfRangeException(nameof(format)),
    };

    private static readonly TableUse[][] Needs =
    [
        [new TableUse("Customer", ["Name"])],
        [new TableUse("Order", ["CustomerId"]), new TableUse("Customer", ["Id"], Principal: true)],
        [new TableUse("Product", ["Id"], Principal: true)],
        [new TableUse("Product", ["Id", "Price"], Data: true)],
        [new TableUse("Customer", null)],
        [new TableUse("Payment", ["Amount"])],
    ];

    [Theory]
    [MemberData(nameof(Formats))]
    public void The_conversion_changes_the_file(string format)
    {
        var converted = Convert(format, DeepTrimmerTests.Designer);

        Assert.NotEqual(DeepTrimmerTests.Designer, converted);
        Assert.DoesNotContain("var id", converted, StringComparison.Ordinal);
        Assert.Equal(DesignerRewriter.CountEntityStatements(DeepTrimmerTests.Designer), DesignerRewriter.CountEntityStatements(converted));
        if (format == "6-10")
        {
            Assert.Contains("SqlServerPropertyBuilderExtensions.UseIdentityColumn(b.Property<int>(\"Id\"));", converted, StringComparison.Ordinal);
        }
        else
        {
            Assert.DoesNotContain("SqlServerPropertyBuilderExtensions.UseIdentityColumn", converted, StringComparison.Ordinal);
        }
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void Deep_trimming_does_not_depend_on_the_format(string format)
    {
        var converted = Convert(format, DeepTrimmerTests.Designer);
        foreach (var uses in Needs)
        {
            var expected = DeepTrimmer.Trim(DeepTrimmerTests.Designer, new ModelNeeds(uses));
            var actual = DeepTrimmer.Trim(converted, new ModelNeeds(uses));

            Assert.Equal(expected is null ? null : Convert(format, expected.Text), actual?.Text);
            Assert.Equal(expected?.KeptEntities, actual?.KeptEntities);
            Assert.Equal(expected?.KeyOnlyEntities, actual?.KeyOnlyEntities);
            if (actual is not null)
            {
                Assert.True(DesignerRewriter.IsTrimOf(actual.Text, converted), string.Join(", ", uses));
            }
        }
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void Partial_and_whole_file_trimming_do_not_depend_on_the_format(string format)
    {
        var converted = Convert(format, DeepTrimmerTests.Designer);

        Assert.Equal(Convert(format, DesignerRewriter.Trim(DeepTrimmerTests.Designer).Text), DesignerRewriter.Trim(converted).Text);
        foreach (var tables in new[] { new[] { "Customer" }, ["Order"], ["Product", "Payment"] })
        {
            var expected = PartialTrimmer.Trim(DeepTrimmerTests.Designer, tables);
            var actual = PartialTrimmer.Trim(converted, tables);

            Assert.Equal(expected is null ? null : Convert(format, expected.Text), actual?.Text);
            Assert.Equal(expected?.KeptEntities, actual?.KeptEntities);
        }
    }
}
