using Xunit;
// ReSharper disable StringLiteralTypo

namespace PayrollEngine.Lex.Tests;

/// <summary>Statutory number formats: dot operator decimals, scale abbreviations, minor currency units,
/// written dates, percent column headers and the year findings of a partial entry</summary>
public class NumberFormatTests
{
    private static Entry Entry(string content, string unit = null, string quote = null) => new()
    {
        Key = "Test.2026",
        Content = content,
        Unit = unit,
        SourceQuote = quote,
        SourceUrls = ["https://example.org/doc"]
    };

    private static SourceDocument Sections(params string[] texts) =>
        new() { State = SourceState.Readable, Sections = texts.Select((x, i) => ($"Page {i + 1}", x)).ToList() };

    private static SourceResult Verify(string content, string text, string unit = null, string validFrom = null) =>
        SourceVerifier.Verify(Entry(content, unit), Sections(text), validFrom);

    private static string Page(string body) =>
        "<html><body>" + body + "<h2>Notes</h2><p>" + string.Concat(Enumerable.Repeat("filler text ", 60)) + "</p></body></html>";

    private static SourceResult VerifyHtml(string content, string body, string unit = null, string validFrom = null) =>
        SourceVerifier.Verify(Entry(content, unit), SourceDocument.FromHtml(Page(body)), validFrom);

    // dot operator decimals ---------------------------------------------------

    [Theory]
    [InlineData("a rate of 4\u22c585% of the taxable wages", 4.85)]
    [InlineData("a rate of 4\u00b785% of the taxable wages", 4.85)]
    [InlineData("a rate of 4\u221985% of the taxable wages", 4.85)]
    [InlineData("a surcharge of 0\u22c5005 of the wages", 0.005)]
    public void DotOperator_BetweenDigits_IsDecimalPoint(string text, double expected) =>
        Assert.Contains((decimal)expected, SourceDocument.Numbers(text));

    [Fact]
    public void DotOperator_Percentage_IsFound() =>
        Assert.Equal(SourceMatch.Found, Verify("0.0485", "The rate is 4\u22c585% of the taxable wages.", "rate").Match);

    [Theory]
    [InlineData("col\u00b7legi", "col\u00b7legi")]
    [InlineData("12 \u00b7 34", "12 \u00b7 34")]
    [InlineData("item 4\u00b7", "item 4\u00b7")]
    [InlineData("\u00b785", "\u00b785")]
    [InlineData("4\u22c585", "4.85")]
    public void DotOperator_OnlyBetweenDigits(string text, string expected) =>
        Assert.Equal(expected, SourceScript.Normalize(text));

    [Fact]
    public void DotOperator_WithSpaces_IsNoDecimal() =>
        Assert.DoesNotContain(12.34m, SourceDocument.Numbers("values 12 \u00b7 34"));

    // scale abbreviations -----------------------------------------------------

    [Theory]
    [InlineData("wages above $10m in the year", 10000000)]
    [InlineData("wages above $1.5m in the year", 1500000)]
    [InlineData("wages above $10M in the year", 10000000)]
    [InlineData("wages above $150 million in the year", 150000000)]
    [InlineData("wages above 10 billion in the year", 10000000000)]
    [InlineData("wages above $2bn in the year", 2000000000)]
    [InlineData("wages above US$1.5bn in the year", 1500000000)]
    [InlineData("a threshold of $250k per year", 250000)]
    [InlineData("a threshold of \u20ac 2m per year", 2000000)]
    public void ScaleAbbreviation_AfterCurrencyAmount_IsScaled(string text, double expected) =>
        Assert.Contains((decimal)expected, SourceDocument.Numbers(text));

    [Theory]
    [InlineData("a cable length of 10m", 10000000)]
    [InlineData("a distance of 10 m", 10000000)]
    [InlineData("an amount of $10 m", 10000000)]
    [InlineData("a 5k run", 5000)]
    [InlineData("a dose of $10mg", 10000000)]
    [InlineData("a distance of 10km", 10000)]
    [InlineData("subsection 10k applies", 10000)]
    public void ScaleAbbreviation_WithoutCurrencyAmount_IsNoScale(string text, double unexpected) =>
        Assert.DoesNotContain((decimal)unexpected, SourceDocument.Numbers(text));

    [Fact]
    public void ScaleAbbreviation_SingleNumber_IsWeakLikeScaleWord()
    {
        var result = Verify("10000000", "A surcharge applies to wages above $10m.");

        Assert.Equal(SourceMatch.Ambiguous, result.Match);
        Assert.Equal("number in words", result.Ambiguity);
    }

    [Fact]
    public void ScaleAbbreviation_InBundle_IsFound() =>
        Assert.Equal(SourceMatch.Found,
            Verify("{\"Threshold1\":10000000,\"Threshold2\":100000000,\"Deduction\":45833}",
                "Surcharge on wages above $10m and $100m, reduced by $45,833.", "mixed").Match);

    // minor currency units ----------------------------------------------------

    [Theory]
    [InlineData("an allowance of 91 cents", 0.91)]
    [InlineData("a rate of 88 cents per kilometre", 0.88)]
    [InlineData("a rate of 1 cent per item", 0.01)]
    [InlineData("a rate of 12.5 cents per unit", 0.125)]
    [InlineData("eine Pauschale von 30 Cent je Kilometer", 0.3)]
    [InlineData("une indemnit\u00e9 de 50 centimes", 0.5)]
    [InlineData("una dieta de 26 c\u00e9ntimos por kil\u00f3metro", 0.26)]
    [InlineData("the rate for travel on or after 1 July 2024 is 88\ncents per kilometre.", 0.88)]
    public void MinorUnit_AfterNumeral_IsScaled(string text, double expected) =>
        Assert.Contains((decimal)expected, SourceDocument.Numbers(text));

    [Theory]
    [InlineData("a rate of 5 per cent", 0.05)]
    [InlineData("a rate of 91c per kilometre", 0.91)]
    [InlineData("a width of 91 centimetres", 0.91)]
    [InlineData("a rate of 1,000 cents", 10)]
    [InlineData("5 Schedules\n6 Cents per kilometre rate", 0.06)]
    [InlineData("a rate of 88\n\ncents per kilometre", 0.88)]
    public void MinorUnit_NoFalseMatch(string text, double unexpected) =>
        Assert.DoesNotContain((decimal)unexpected, SourceDocument.Numbers(text));

    [Fact]
    public void MinorUnit_InBundle_IsFound()
    {
        var result = Verify("{\"CentsPerKmRate\":0.88,\"BusinessKmLimit\":5000}",
            "The rate is 88 cents per kilometre for up to 5,000 business kilometres.", "mixed");

        Assert.Equal(SourceMatch.Found, result.Match);
    }

    [Fact]
    public void MinorUnit_CurrencyUnit_IsFound() =>
        Assert.Equal(1, Verify("0.88", "The rate is 88 cents per kilometre.", "EUR").NumbersFound);

    [Fact]
    public void MinorUnit_OfAdditionalLanguage_IsScaled()
    {
        using var folder = new LanguageFolder(("da.json",
            """{ "language": "da", "minorUnits": [{ "word": "øre", "factor": 0.01 }] }"""));

        Assert.Contains(0.5m, SourceNumbers.Scan("50 øre pr. kilometer", folder.Get("da")).Words);
        Assert.DoesNotContain(0.5m, SourceNumbers.Scan("50 øre pr. kilometer", LanguageSet.Get(["en"])).Words);
    }

    // written dates -----------------------------------------------------------

    [Theory]
    [InlineData("commences on 1 January 2026", 20260101)]
    [InlineData("commences on January 1, 2026", 20260101)]
    [InlineData("rates to 31 March 2027", 20270331)]
    [InlineData("rates to 31st March 2027", 20270331)]
    [InlineData("rates to Mar 31, 2027", 20270331)]
    [InlineData("gültig ab 1. Januar 2026", 20260101)]
    [InlineData("à compter du 1er janvier 2026", 20260101)]
    [InlineData("a partir del 1 de enero de 2026", 20260101)]
    public void WrittenDate_IsDateValue(string text, double expected) =>
        Assert.Contains((decimal)expected, SourceDocument.Numbers(text));

    [Theory]
    [InlineData("commences on 1 January", 20260101)]
    [InlineData("commences in January 2026", 20260101)]
    [InlineData("commences on 31 February 2026", 20260231)]
    [InlineData("commences on 1 January 20261", 20260101)]
    public void WrittenDate_Incomplete_IsNoDateValue(string text, double unexpected) =>
        Assert.DoesNotContain((decimal)unexpected, SourceDocument.Numbers(text));

    [Fact]
    public void IsoDateContent_IsNotLookedUp() =>
        Assert.Equal([150m], EntryNumbers.ContentNumbers("{\"From\":\"2026-10-01\",\"Limit\":150}"));

    [Fact]
    public void DateNumberContent_WrittenDate_IsFound() =>
        Assert.Equal(SourceMatch.Found,
            Verify("{\"GrossUp\":1.8868,\"GrossUpValidTo\":20270331}",
                "Type 2 gross-up rate (to 31 March 2027): 1.8868", "mixed", "2026-07-01").Match);

    [Fact]
    public void DateNumberContent_DateWithoutYear_IsNotFound() =>
        Assert.Equal(SourceMatch.NotFound, Verify("20260101", "The special rate applies from 1 January.").Match);

    [Fact]
    public void WrittenDate_NextToOtherYear_IsNotYearWeak()
    {
        // the year is part of the date value: the 2025 next to it does not weaken it
        var result = Verify("20260331", "The 2025 gross-up rate applies until 31 March 2026.", validFrom: "2026-01-01");

        Assert.Equal(SourceMatch.Found, result.Match);
        Assert.Null(result.Ambiguity);
    }

    [Fact]
    public void WrittenDate_InQuote_IsNotYearWeak() =>
        Assert.Equal(SourceMatch.Found,
            SourceVerifier.Verify(Entry("20260331", quote: "The 2025 gross-up rate applies until 31 March 2026"),
                Sections("The 2025 gross-up rate applies until 31 March 2026."), "2027-01-01").Match);

    // percent column headers --------------------------------------------------

    private const string RateTable =
        "<table><tr><th>Period</th><th>Contribution rate (%)</th><th>Age limit</th></tr>" +
        "<tr><td>1 July 2025 to 30 June 2026</td><td>12.00</td><td>18</td></tr>" +
        "<tr><td>1 July 2024 to 30 June 2025</td><td>11.50</td><td>18</td></tr></table>";

    [Theory]
    [InlineData(null)]
    [InlineData("rate")]
    [InlineData("mixed")]
    public void PercentHeader_ValueInColumn_IsFound(string unit) =>
        Assert.Equal(SourceMatch.Found, VerifyHtml("{\"Rate\":0.12,\"Hours\":30}",
            RateTable + "<p>Part-time employees working not more than 30 hours per week.</p>", unit).Match);

    [Theory]
    [InlineData("Rate (%)")]
    [InlineData("in %")]
    [InlineData("%")]
    [InlineData("Rate [%]")]
    [InlineData("Rate in percent")]
    [InlineData("Satz in Prozent")]
    [InlineData("Taux (%)")]
    public void PercentHeader_Variants_AreFound(string header) =>
        Assert.Equal(1, VerifyHtml("0.0735",
            $"<table><tr><th>Wages</th><th>{header}</th></tr><tr><td>above 50,000,000</td><td>7.35</td></tr></table>",
            "rate").NumbersFound);

    [Theory]
    [InlineData("Percentage")]
    [InlineData("Rate (% of wages)")]
    [InlineData("Rate 2%")]
    [InlineData("Rate")]
    public void PercentHeader_OtherHeader_IsNotFound(string header) =>
        Assert.Equal(SourceMatch.NotFound, VerifyHtml("0.0735",
            $"<table><tr><th>Wages</th><th>{header}</th></tr><tr><td>above 50,000,000</td><td>7.35</td></tr></table>",
            "rate").Match);

    [Fact]
    public void PercentHeader_ValueInOtherColumn_IsNotFound() =>
        Assert.Equal(SourceMatch.NotFound, VerifyHtml("0.12",
            "<table><tr><th>Rate (%)</th><th>Amount</th></tr><tr><td>11.50</td><td>12.00</td></tr></table>",
            "rate").Match);

    [Fact]
    public void PercentHeader_RowWithMissingCell_IsNotFound() =>
        Assert.Equal(SourceMatch.NotFound, VerifyHtml("0.12",
            "<table><tr><th>Period</th><th>Note</th><th>Rate (%)</th></tr>" +
            "<tr><td>2026</td><td></td><td>12.00</td></tr></table>", "rate").Match);

    [Fact]
    public void PercentHeader_CellWithText_IsNotFound() =>
        Assert.Equal(SourceMatch.NotFound, VerifyHtml("0.12",
            "<table><tr><th>Period</th><th>Rate (%)</th></tr><tr><td>2026</td><td>12.00 (estimate)</td></tr></table>",
            "rate").Match);

    [Theory]
    [InlineData("factor")]
    [InlineData("EUR")]
    public void PercentHeader_UnitWithoutRate_IsNotFound(string unit) =>
        Assert.Equal(SourceMatch.NotFound, VerifyHtml("0.12", RateTable, unit).Match);

    [Fact]
    public void PercentHeader_NextTableHeader_EndsColumn() =>
        Assert.Equal(SourceMatch.NotFound, VerifyHtml("0.12",
            "<table><tr><th>Band</th><th>Rate (%)</th></tr><tr><td>A</td><td>11.50</td></tr></table>" +
            "<table><tr><th>Band</th><th>Amount ($)</th></tr><tr><td>B</td><td>12.00</td></tr></table>",
            "rate").Match);

    [Fact]
    public void PercentHeader_CellsWithBlocks_IsFound() =>
        Assert.Equal(SourceMatch.Found, VerifyHtml("0.12",
            "<table><caption>Table 4: Contribution rates</caption><thead><tr>" +
            "<th>\n<p>Period</p>\n</th><th>\n<p>General contribution rate (%)</p>\n</th>" +
            "<th>\n<p>Transitional rate (%) for members<br>\n(from 1&nbsp;July 2016)</p>\n</th></tr></thead>" +
            "<tbody><tr><td>\n<p>1&nbsp;July 2025 onwards</p>\n</td><td>\n<p class=\"right\">12.00</p>\n</td>" +
            "<td>\n<p class=\"right\">10</p>\n</td></tr>" +
            "<tr><td>\n<p>1&nbsp;July 2024 – 30&nbsp;June 2025</p>\n</td><td>\n<p class=\"right\">11.50</p>\n</td>" +
            "<td>\n<p class=\"right\">9</p>\n</td></tr></tbody></table>", "rate", "2025-07-01").Match);

    [Fact]
    public void PercentHeader_TextWithoutCells_IsNotFound() =>
        Assert.Equal(SourceMatch.NotFound,
            Verify("0.12", "Period General contribution rate %\n1 July 2025 30 June 2026 12.00 10", "rate").Match);

    [Fact]
    public void PercentHeader_RowYear_IsRated()
    {
        var result = VerifyHtml("0.115", RateTable, "rate", "2025-07-01");

        Assert.Equal(SourceMatch.Ambiguous, result.Match);
        Assert.Equal(SourceVerifier.MultiYearAmbiguity, result.Ambiguity);
    }

    // year findings of a partial entry ----------------------------------------

    private const string YearTable =
        "Contribution rates by year. 2023: employee rate 0.31%, wage base $148,200. " +
        "2024: employee rate 0.27%, wage base $152,700. 2025: employee rate 0.19%, wage base $157,300.";

    [Fact]
    public void Partial_ReportsYearWeakNumbersFound()
    {
        var result = Verify("{\"Rate\":0.0031,\"WageBase\":148200,\"Limit\":4321}", YearTable, "mixed", "2025-01-01");

        Assert.Equal(SourceMatch.Partial, result.Match);
        Assert.Equal(["4321"], result.Missing);
        Assert.Equal(SourceVerifier.MultiYearAmbiguity + " (0.0031, 148200)", result.Ambiguity);
        Assert.False(result.CanWrite);
    }

    [Fact]
    public void Partial_WithoutYearWeakNumbers_HasNoAmbiguity()
    {
        var result = Verify("{\"Rate\":0.0019,\"WageBase\":157300,\"Limit\":4321}", YearTable, "mixed", "2025-01-01");

        Assert.Equal(SourceMatch.Partial, result.Match);
        Assert.Null(result.Ambiguity);
    }

    [Fact]
    public void Partial_WithoutValidFrom_HasNoAmbiguity() =>
        Assert.Null(Verify("{\"Rate\":0.0031,\"WageBase\":148200,\"Limit\":4321}", YearTable, "mixed").Ambiguity);

    [Fact]
    public void Partial_WithQuote_ReportsYearWeakNumbersFound()
    {
        var result = SourceVerifier.Verify(
            Entry("{\"Rate\":0.0031,\"WageBase\":148200,\"Limit\":4321}", "mixed",
                "2023: employee rate 0.31%, wage base $148,200"),
            Sections(YearTable), "2025-01-01");

        Assert.Equal(SourceMatch.Partial, result.Match);
        Assert.Equal(SourceVerifier.MultiYearAmbiguity + " (0.0031, 148200)", result.Ambiguity);
    }

    [Fact]
    public void NotFound_HasNoAmbiguity() =>
        Assert.Null(Verify("{\"Limit\":4321,\"Cap\":9876}", YearTable, "mixed", "2025-01-01").Ambiguity);
}
