using Xunit;

namespace PayrollEngine.Lex.Tests;

public class HtmlReaderTests
{
    [Fact]
    public void ScriptStyleAndComments_AreDropped()
    {
        var sections = HtmlReader.Read(
            "<p>visible 100</p><script>var x = \"<p>4711</p>\";</script><style>p { width: 4712px }</style>" +
            "<!-- hidden 4713 --><noscript>4714</noscript><p>after</p>");
        var text = string.Join("\n", sections.Select(s => s.Text));
        Assert.Contains("visible 100", text);
        Assert.Contains("after", text);
        Assert.DoesNotContain("4711", text);
        Assert.DoesNotContain("4712", text);
        Assert.DoesNotContain("4713", text);
        Assert.DoesNotContain("4714", text);
    }

    [Fact]
    public void Headings_SplitSections()
    {
        var sections = HtmlReader.Read("<p>intro</p><h2 class=\"x\">Tax <b>rates</b></h2><p>40%</p><h3>Limits</h3><p>12,570</p>");
        Assert.Equal([HtmlReader.StartHeading, "Tax rates", "Limits"], sections.Select(s => s.Heading));
        Assert.Equal("40%", sections[1].Text);
    }

    [Fact]
    public void TableCells_AreSeparated_RowsAreLines()
    {
        var sections = HtmlReader.Read("<table><tr><th>Band</th><th>Rate</th></tr><tr><td>12</td><td>345</td></tr></table>");
        var text = Assert.Single(sections).Text;
        Assert.Equal("Band\tRate\n12\t345", text);
        Assert.DoesNotContain(12345m, SourceDocument.Numbers(text));
    }

    [Fact]
    public void ParagraphsInCells_StayOnTheRowLine()
    {
        var sections = HtmlReader.Read(
            "<table><tr><th><p>Band</p></th><th><p>Rate</p></th></tr>" +
            "<tr><td>\n<p>A</p>\n</td><td><p class=\"right\">12.00</p><p>note</p></td></tr></table>");
        Assert.Equal("Band\tRate\nA\t12.00 note", Assert.Single(sections).Text);
    }

    [Fact]
    public void LineBreakInHeaderCell_IsSpace()
    {
        var sections = HtmlReader.Read(
            "<table><thead><tr><th><p>Period</p></th><th><p>Reduced rate (%)<br>(from 1&nbsp;July)</p></th></tr></thead>" +
            "<tbody><tr><td><p>Current</p></td><td><p>7.50</p></td></tr></tbody></table>");
        Assert.Equal("Period\tReduced rate (%) (from 1 July)\nCurrent\t7.50", Assert.Single(sections).Text);
    }

    [Fact]
    public void ListInCell_StaysOnTheRowLine()
    {
        var sections = HtmlReader.Read(
            "<table><tr><td>Group</td><td><ul><li>first</li><li>second</li></ul></td><td>250</td></tr></table>");
        Assert.Equal("Group\tfirst second\t250", Assert.Single(sections).Text);
    }

    [Fact]
    public void NestedTable_IsReadAsOwnTable()
    {
        var sections = HtmlReader.Read(
            "<table><tr><td><p>Outer</p><table><tr><td>Inner A</td><td>10</td></tr><tr><td>Inner B</td><td>20</td></tr>" +
            "</table><p>after inner</p></td><td>99</td></tr><tr><td>Next</td><td>30</td></tr></table><p>Page text</p>");
        Assert.Equal("Outer\nInner A\t10\nInner B\t20\nafter inner\t99\nNext\t30\nPage text", Assert.Single(sections).Text);
    }

    [Fact]
    public void UnclosedCells_AreClosedByRowAndTableEnd()
    {
        var sections = HtmlReader.Read(
            "<table><tr><th>Band<th>Rate<tr><td><p>A</p><td><p>5</p><tr><td>B<td>6</table><p>first</p><p>second</p>");
        Assert.Equal("Band\tRate\nA\t5\nB\t6\nfirst\nsecond", Assert.Single(sections).Text);
    }

    [Fact]
    public void BlocksOutsideCells_AreLines()
    {
        var sections = HtmlReader.Read("<div><p>one</p><p>two<br>three</p></div><table><tr><td>x</td></tr></table><p>four</p>");
        Assert.Equal("one\ntwo\nthree\nx\nfour", Assert.Single(sections).Text);
    }

    [Fact]
    public void HeadingInCell_StartsSection()
    {
        var sections = HtmlReader.Read("<table><tr><td><h2>Rates</h2><p>first</p><p>second</p></td></tr></table><p>after</p>");
        Assert.Equal("Rates", sections.Single().Heading);
        Assert.Equal("first second\nafter", sections.Single().Text);
    }

    [Fact]
    public void Entities_AreDecoded()
    {
        var text = Assert.Single(HtmlReader.Read("<p>1&nbsp;000 &euro; &amp; employer&#8217;s share</p>")).Text;
        Assert.Equal("1 000 € & employer’s share", text);
        Assert.Contains(1000m, SourceDocument.Numbers(text));
    }

    [Fact]
    public void QuotedAttributeWithGreaterThan_IsPartOfTheTag()
    {
        var text = Assert.Single(HtmlReader.Read("<a title=\"a > b\" href='x>y'>link</a> text")).Text;
        Assert.Equal("link text", text);
    }

    [Fact]
    public void UnclosedHeading_EndsAtNextHeading()
    {
        var sections = HtmlReader.Read("<h2>First<h2>Second</h2><p>body</p>");
        Assert.Equal("Second", sections.Single().Heading);
    }

    [Fact]
    public void UnterminatedTag_IsText()
    {
        var text = Assert.Single(HtmlReader.Read("<p>value 5 < 7 and more")).Text;
        Assert.Contains("value 5", text);
    }

    [Fact]
    public void InlineElements_KeepWordsApart()
    {
        var text = Assert.Single(HtmlReader.Read("<p><span>rate</span><span>8.5</span></p>")).Text;
        Assert.Equal("rate 8.5", text);
    }
}
