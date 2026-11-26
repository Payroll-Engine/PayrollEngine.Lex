using Xunit;
// ReSharper disable StringLiteralTypo

namespace PayrollEngine.Lex.Tests;

public class SourceNumbersTests
{
    private static Entry Entry(string content) => new()
    {
        Key = "Test.2026",
        Content = content,
        SourceUrls = ["https://example.org/doc"]
    };

    private static SourceDocument Sections(params string[] texts) =>
        new() { State = SourceState.Readable, Sections = texts.Select((x, i) => ($"Page {i + 1}", x)).ToList() };

    [Fact]
    public void SpaceSeparatedColumns_AreSingleNumbers()
    {
        var numbers = SourceNumbers.Scan("Group A 2 110 30 140").Numerals;

        Assert.Contains(2m, numbers);
        Assert.Contains(110m, numbers);
        Assert.Contains(30m, numbers);
        Assert.Contains(140m, numbers);
    }

    [Fact]
    public void SpaceSeparatedColumns_KeepGroupReading()
    {
        var numbers = SourceNumbers.Scan("Group A 2 110 30 140").Numerals;

        Assert.Contains(2110m, numbers);
        Assert.Contains(30140m, numbers);
    }

    [Theory]
    [InlineData("The limit is $1 500 000 per year.", 1500000)]
    [InlineData("The limit is 12 500 000 per year.", 12500000)]
    [InlineData("Le plafond est de 47 100 euros.", 47100)]
    [InlineData("Het maximum is 1 250,50 euro.", 1250.50)]
    public void SpaceGroupSeparator_IsGroupReading(string text, double value) =>
        Assert.Contains((decimal)value, SourceNumbers.Scan(text).Numerals);

    [Fact]
    public void SpaceGroupSeparator_LeadingZeroGroup_IsNoColumn()
    {
        var numbers = SourceNumbers.Scan("The limit is $1 500 000 per year.").Numerals;

        Assert.DoesNotContain(0m, numbers);
    }

    [Theory]
    [InlineData("Limit 1\u00a0500")]
    [InlineData("Limit 1\u202f500")]
    [InlineData("Limit 1.500")]
    [InlineData("Limit 1,500")]
    [InlineData("Limit 1'500")]
    [InlineData("Limit 1 500,50")]
    public void OtherSeparators_AreNoColumns(string text) =>
        Assert.DoesNotContain(500m, SourceNumbers.Scan(text).Numerals);

    [Fact]
    public void SpaceSeparatedColumns_HitPositionOfColumn()
    {
        const string text = "Group A 2 110 30 140";

        var hit = Assert.Single(SourceNumbers.Scan(text).Hits(110m, PercentLookup.None));

        Assert.Equal((10, 3), hit);
    }

    [Fact]
    public void SpaceSeparatedColumns_WrittenDigitsOfColumn() =>
        Assert.Equal(3, SourceNumbers.Scan("Group A 2 110 30 140").WrittenDigits(140m, PercentLookup.None));

    [Fact]
    public void SpaceSeparatedColumns_PercentSignFollowsLastColumn()
    {
        var numbers = SourceNumbers.Scan("Band 7 321 47 368%");

        Assert.Contains(368m, numbers.Percents);
        Assert.DoesNotContain(47m, numbers.Percents);
        Assert.DoesNotContain(321m, numbers.Percents);
    }

    [Fact]
    public void TableRowWithSpaceSeparatedColumns_IsFound()
    {
        var result = SourceVerifier.Verify(
            Entry("[{\"Band\":7,\"Base\":321,\"Extra\":47,\"Total\":368},{\"Band\":8,\"Base\":432,\"Extra\":58,\"Total\":490}]"),
            Sections("Table of example amounts for XX\n7 321 47 368\n8 432 58 490"),
            "2026-01-01");

        Assert.Equal(result.NumbersTotal, result.NumbersFound);
    }
}
