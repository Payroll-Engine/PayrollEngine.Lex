using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
// ReSharper disable CommentTypo

namespace PayrollEngine.Lex;

/// <summary>
/// Numbers of a source text: numerals (every separator interpretation), numerals followed by a percent sign
/// (<c>%</c> or a percent word of a language: <c>percent</c>, <c>per centum</c>, <c>Prozent</c>,
/// <c>pour cent</c>) or below a percent column header of a table (<c>Rate (%)</c>), numbers in words (scales,
/// scale abbreviations after a currency sign, minor currency units and fractions of the languages, see
/// <see cref="LanguageSet"/>) and written dates as yyyyMMdd (<c>1 January 2026</c>: 20260101). Digits of other
/// scripts are read as ASCII digits, a dot operator between digits as decimal point (see <see cref="SourceScript"/>).
/// </summary>
internal sealed class SourceNumbers
{
    /// <summary>Numerals as normalized decimal values</summary>
    internal HashSet<decimal> Numerals { get; } = [];

    /// <summary>Numerals followed by <c>%</c> or a percent word (<c>percent</c>, <c>Prozent</c>, <c>por ciento</c>),
    /// or alone in a table cell below a percent column header (<c>Rate (%)</c> over <c>12.00</c>)</summary>
    internal HashSet<decimal> Percents { get; } = [];

    /// <summary>Numbers in words: <c>$1 million</c>, <c>$10m</c>, <c>2.5 lakh</c>, <c>1,5 Mio.</c>, <c>91 cents</c>,
    /// <c>one-half</c>, <c>time and a half</c></summary>
    internal HashSet<decimal> Words { get; } = [];

    /// <summary>Written dates with day, month name and year as yyyyMMdd (<c>31 March 2027</c>: 20270331)</summary>
    internal HashSet<decimal> Dates { get; } = [];

    // a written date carries its own year: its hits are not rated by the years around them
    private readonly HashSet<(int Index, int Length)> dateHits = [];

    /// <summary>Digits of a written date: as distinctive as the number yyyyMMdd</summary>
    private const int DateDigits = 8;

    // fewest digits of a numeral as written in the text, without separators: 4,300 has 4, 1.2% has 2
    private readonly Dictionary<decimal, int> numeralDigits = [];
    private readonly Dictionary<decimal, int> percentDigits = [];

    // text positions (index, length) of the hits per value
    private readonly Dictionary<decimal, List<(int Index, int Length)>> numeralHits = [];
    private readonly Dictionary<decimal, List<(int Index, int Length)>> percentHits = [];
    private readonly Dictionary<decimal, List<(int Index, int Length)>> wordHits = [];

    /// <summary>
    /// Text positions of the hits of a number: as numeral, in words or, below 1, as percentage (0.085 as 8.5%)
    /// </summary>
    /// <param name="number">Entry number</param>
    /// <param name="percent">Lookup of a value below 1 as percentage</param>
    internal IEnumerable<(int Index, int Length)> Hits(decimal number, PercentLookup percent)
    {
        var value = Math.Round(number, 6);
        var hits = Enumerable.Empty<(int Index, int Length)>();
        if (numeralHits.TryGetValue(value, out var numerals))
        {
            hits = hits.Concat(numerals);
        }
        if (wordHits.TryGetValue(value, out var words))
        {
            hits = hits.Concat(words);
        }
        if (percent != PercentLookup.None && number < 1m)
        {
            var points = Math.Round(number * 100m, 6);
            if (percentHits.TryGetValue(points, out var percents))
            {
                hits = hits.Concat(percents);
            }
            if (percent == PercentLookup.Points && numeralHits.TryGetValue(points, out var plain))
            {
                hits = hits.Concat(plain);
            }
        }
        return hits.Distinct();
    }

    /// <summary>
    /// The hit is a written date (<c>1 January 2026</c>): the year is part of the value, the hit has no year context
    /// </summary>
    internal bool IsDate((int Index, int Length) hit) => dateHits.Contains(hit);

    private static void AddHit(Dictionary<decimal, List<(int Index, int Length)>> hits, decimal value, int index, int length)
    {
        if (!hits.TryGetValue(value, out var list))
        {
            hits[value] = list = [];
        }
        list.Add((index, length));
    }

    private static void AddHit(Dictionary<decimal, List<(int Index, int Length)>> hits, decimal value, Match match) =>
        AddHit(hits, value, match.Index, match.Length);

    /// <summary>
    /// Numerals, numbers in words and written dates
    /// </summary>
    internal HashSet<decimal> All() => [.. Numerals, .. Words, .. Dates];

    /// <summary>
    /// Test if the text holds a number: as numeral, in words or, below 1, as percentage (0.085 as 8.5%)
    /// </summary>
    /// <param name="number">Entry number</param>
    /// <param name="percent">Lookup of a value below 1 as percentage</param>
    internal bool Contains(decimal number, PercentLookup percent) =>
        WrittenDigits(number, percent) != null || Words.Contains(Math.Round(number, 6));

    /// <summary>
    /// Test if the text holds a number in words only, not as numeral or percentage
    /// </summary>
    internal bool IsWordOnly(decimal number, PercentLookup percent) =>
        WrittenDigits(number, percent) == null && Words.Contains(Math.Round(number, 6));

    /// <summary>
    /// Fewest digits of the number as written in the text (numeral or percentage), null when the text
    /// holds no numeral of it
    /// </summary>
    internal int? WrittenDigits(decimal number, PercentLookup percent)
    {
        int? digits = numeralDigits.TryGetValue(Math.Round(number, 6), out var numeral) ? numeral : null;
        if (percent == PercentLookup.None || number >= 1m)
        {
            return digits;
        }
        var points = Math.Round(number * 100m, 6);
        if (percentDigits.TryGetValue(points, out var written))
        {
            digits = Math.Min(digits ?? written, written);
        }
        if (percent == PercentLookup.Points && numeralDigits.TryGetValue(points, out var plain))
        {
            digits = Math.Min(digits ?? plain, plain);
        }
        return digits;
    }

    private static void AddDigits(Dictionary<decimal, int> digits, decimal value, int count) =>
        digits[value] = digits.TryGetValue(value, out var existing) ? Math.Min(existing, count) : count;

    /// <summary>
    /// Scan a text; digits of other scripts are normalized first (positions remain valid)
    /// </summary>
    /// <param name="text">Source text</param>
    /// <param name="languages">Languages of the percent, scale and fraction words, default: all languages</param>
    internal static SourceNumbers Scan(string text, LanguageSet languages = null)
    {
        var numbers = new SourceNumbers();
        if (string.IsNullOrEmpty(text))
        {
            return numbers;
        }
        languages ??= LanguageSet.All;
        text = SourceScript.Normalize(text);
        foreach (Match match in NumberToken.Matches(text))
        {
            var percent = languages.PercentSign.IsMatch(text, match.Index + match.Length);
            var digits = match.Value.Count(char.IsDigit);
            foreach (var value in Interpretations(match))
            {
                numbers.Numerals.Add(value);
                AddDigits(numbers.numeralDigits, value, digits);
                AddHit(numbers.numeralHits, value, match);
                if (percent)
                {
                    numbers.Percents.Add(value);
                    AddDigits(numbers.percentDigits, value, digits);
                    AddHit(numbers.percentHits, value, match);
                }
            }
            var columns = SpaceColumns(match).ToList();
            foreach (var (value, index, length) in columns)
            {
                numbers.Numerals.Add(value);
                AddDigits(numbers.numeralDigits, value, length);
                AddHit(numbers.numeralHits, value, index, length);
            }
            // the percent sign follows the last column only
            if (percent && columns.Count > 0 && columns[^1].Index + columns[^1].Length == match.Index + match.Length)
            {
                var (value, index, length) = columns[^1];
                numbers.Percents.Add(value);
                AddDigits(numbers.percentDigits, value, length);
                AddHit(numbers.percentHits, value, index, length);
            }
        }
        numbers.AddScaled(text, languages.ScaleWord, "scale", languages.Scales);
        numbers.AddScaled(text, languages.ScaleAbbreviation, "scale", languages.ScaleAbbreviationFactors);
        numbers.AddScaled(text, languages.MinorUnit, "unit", languages.MinorUnitFactors);
        foreach (Match match in languages.FractionWord.Matches(text))
        {
            var value = match.Groups["half"].Success ? 0.5m : match.Groups["double"].Success ? 2m : 1.5m;
            numbers.Words.Add(value);
            AddHit(numbers.wordHits, value, match);
        }
        foreach (Match match in languages.WrittenDate.Matches(text))
        {
            if (languages.DateValue(match) is { } date)
            {
                numbers.Dates.Add(date);
                AddDigits(numbers.numeralDigits, date, DateDigits);
                AddHit(numbers.numeralHits, date, match);
                numbers.dateHits.Add((match.Index, match.Length));
            }
        }
        numbers.AddPercentColumns(text, languages);
        return numbers;
    }

    /// <summary>
    /// Numbers in words of a numeral with a scale or unit word: the numeral times the factor of the word
    /// </summary>
    private void AddScaled(string text, Regex pattern, string group, IReadOnlyDictionary<string, decimal> factors)
    {
        foreach (Match match in pattern.Matches(text))
        {
            if (decimal.TryParse(match.Groups["number"].Value.Replace(',', '.'), NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out var number) &&
                factors.TryGetValue(match.Groups[group].Value.ToLowerInvariant(), out var factor))
            {
                var value = Math.Round(number * factor, 6);
                Words.Add(value);
                AddHit(wordHits, value, match);
            }
        }
    }

    /// <summary>
    /// Percentages of table columns with a percent header: a table row is a line with tab-separated cells (HTML,
    /// docx and odt tables); a header row has a cell like <c>Rate (%)</c> or <c>in %</c>. The rows below with the
    /// same number of cells, up to the first line with another number of cells, are the rows of the table; a cell
    /// of a percent column that holds one numeral only is a percentage (<c>12.00</c> for 0.12). Rows with fewer
    /// cells (empty cells are dropped by the readers) do not prove the column and end the table.
    /// </summary>
    private void AddPercentColumns(string text, LanguageSet languages)
    {
        List<int> columns = null;
        var cellCount = 0;
        var lineStart = 0;
        while (lineStart <= text.Length)
        {
            var lineEnd = text.IndexOf('\n', lineStart);
            if (lineEnd < 0)
            {
                lineEnd = text.Length;
            }
            var cells = Cells(text, lineStart, lineEnd);
            // a line without a numeral cell is no row: the header of the next table
            if (columns != null && cells.Count == cellCount && cells.Any(c => Numeral(text, c) != null))
            {
                foreach (var column in columns)
                {
                    AddPercentCell(text, cells[column]);
                }
            }
            else
            {
                columns = null;
                var headers = cells.Count < 2
                    ? []
                    : Enumerable.Range(0, cells.Count)
                        .Where(i => languages.PercentHeader.IsMatch(text.Substring(cells[i].Index, cells[i].Length)))
                        .ToList();
                if (headers.Count > 0)
                {
                    columns = headers;
                    cellCount = cells.Count;
                }
            }
            lineStart = lineEnd + 1;
        }
    }

    /// <summary>Tab-separated cells of a line (index, length), trimmed</summary>
    private static List<(int Index, int Length)> Cells(string text, int start, int end)
    {
        var cells = new List<(int Index, int Length)>();
        if (text.IndexOf('\t', start, end - start) < 0)
        {
            return cells;
        }
        var cellStart = start;
        while (cellStart <= end)
        {
            var tab = text.IndexOf('\t', cellStart, end - cellStart);
            var cellEnd = tab < 0 ? end : tab;
            var index = cellStart;
            var last = cellEnd;
            while (index < last && char.IsWhiteSpace(text[index]))
            {
                index++;
            }
            while (last > index && char.IsWhiteSpace(text[last - 1]))
            {
                last--;
            }
            cells.Add((index, last - index));
            cellStart = cellEnd + 1;
        }
        return cells;
    }

    /// <summary>A cell of a percent column: one numeral without other text is a percentage</summary>
    private void AddPercentCell(string text, (int Index, int Length) cell)
    {
        var match = Numeral(text, cell);
        if (match == null)
        {
            return;
        }
        var digits = match.Value.Count(char.IsDigit);
        foreach (var value in Interpretations(match))
        {
            Percents.Add(value);
            AddDigits(percentDigits, value, digits);
            AddHit(percentHits, value, match);
        }
    }

    /// <summary>The numeral that fills a cell, null for an empty cell or a cell with other text</summary>
    private static Match Numeral(string text, (int Index, int Length) cell)
    {
        if (cell.Length == 0)
        {
            return null;
        }
        var match = NumberToken.Match(text, cell.Index, cell.Length);
        return match.Success && match.Index == cell.Index && match.Length == cell.Length ? match : null;
    }

    // lakh grouping (1,50,000 and 20,00,000.50): groups of two digits before the last group of three;
    // a group of three is followed by no digit: 0.0475 is one number, not 0.047 and 5
    private static readonly Regex NumberToken = new(
        @"(?<lakh>\d{1,2}(?:,\d{2})+,\d{3}(?:\.\d+)?)(?!\d|,\d)|\d{1,3}(?:[ \u00a0\u202f.,'’]\d{3})+(?!\d)(?:[.,]\d+)?|\d+(?:[.,]\d+)?",
        RegexOptions.Compiled);

    private static IEnumerable<decimal> Interpretations(Match match)
    {
        if (match.Groups["lakh"].Success)
        {
            // the grouping is unambiguous: one reading only
            if (decimal.TryParse(match.Value.Replace(",", string.Empty), NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out var lakh))
            {
                yield return Math.Round(lakh, 6);
            }
            yield break;
        }
        var token = match.Value;
        // integer reading: every separator is a group separator
        var digits = new string(token.Where(char.IsDigit).ToArray());
        if (digits.Length is > 0 and <= 15 &&
            decimal.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var integer))
        {
            yield return integer;
        }
        // decimal reading: the last '.' or ',' is the decimal separator when 1-4 digits follow,
        // or any number of digits when it is the only separator (0.01675)
        var last = token.LastIndexOfAny(['.', ',']);
        var fractionDigits = token.Length - last - 1;
        if (last > 0 && fractionDigits >= 1 &&
            (fractionDigits <= 4 || token.IndexOfAny(['.', ',', ' ', '\u00a0', '\u202f', '\'', '’']) == last))
        {
            var whole = new string(token[..last].Where(char.IsDigit).ToArray());
            var fraction = token[(last + 1)..];
            if (decimal.TryParse($"{whole}.{fraction}", NumberStyles.Number, CultureInfo.InvariantCulture, out var number))
            {
                yield return Math.Round(number, 6);
            }
        }
    }

    // a single space is a group separator (1 500 000) and a column separator of a table row (2 110 30 140):
    // a token with single spaces as its only separators is also read column by column, besides the group reading;
    // a group with a leading zero (the 000 of 1 500 000) is no column
    private static IEnumerable<(decimal Value, int Index, int Length)> SpaceColumns(Match match)
    {
        var token = match.Value;
        if (match.Groups["lakh"].Success || !token.Contains(' ') || !token.All(x => char.IsDigit(x) || x == ' '))
        {
            yield break;
        }
        var offset = 0;
        foreach (var column in token.Split(' '))
        {
            if ((column.Length == 1 || column[0] != '0') &&
                decimal.TryParse(column, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
            {
                yield return (value, match.Index + offset, column.Length);
            }
            offset += column.Length + 1;
        }
    }
}
