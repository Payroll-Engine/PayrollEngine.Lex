using System;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Version of a package: two to four numeric parts and an optional pre-release suffix
/// (<c>2026.1</c>, <c>2026.1-beta.3</c>, <c>1.3.1</c>). Ordered by the rules of SemVer 2: numeric parts
/// numerically, missing parts count as 0, a pre-release is lower than the same version without suffix,
/// suffixes are compared by SemVer rules ignoring case.
/// </summary>
public sealed partial class PackageVersion : IComparable<PackageVersion>, IEquatable<PackageVersion>
{
    [GeneratedRegex(@"^\d+(\.\d+){1,3}(-[0-9A-Za-z][0-9A-Za-z.-]*)?$", RegexOptions.CultureInvariant)]
    private static partial Regex VersionPattern();

    private readonly string text;
    private readonly BigInteger[] numbers;
    private readonly string[] prerelease;

    private PackageVersion(string text, BigInteger[] numbers, string[] prerelease)
    {
        this.text = text;
        this.numbers = numbers;
        this.prerelease = prerelease;
    }

    /// <summary>
    /// Parse a version text
    /// </summary>
    /// <param name="text">Version text</param>
    /// <param name="version">The version, null when the text is no valid version</param>
    /// <returns>True for a valid version</returns>
    public static bool TryParse(string text, out PackageVersion version)
    {
        version = null;
        if (string.IsNullOrEmpty(text) || !VersionPattern().IsMatch(text))
        {
            return false;
        }
        var dash = text.IndexOf('-');
        var numberText = dash < 0 ? text : text[..dash];
        var suffix = dash < 0 ? null : text[(dash + 1)..];
        var prerelease = suffix?.Split('.');
        // an empty identifier (two dots, trailing dot) is no valid SemVer suffix
        if (prerelease != null && prerelease.Any(string.IsNullOrEmpty))
        {
            return false;
        }
        var numbers = numberText.Split('.').Select(x => BigInteger.Parse(x, CultureInfo.InvariantCulture)).ToArray();
        version = new PackageVersion(text, numbers, prerelease ?? []);
        return true;
    }

    /// <summary>
    /// Parse a version text
    /// </summary>
    /// <param name="text">Version text</param>
    /// <exception cref="FormatException">The text is no valid version</exception>
    public static PackageVersion Parse(string text) =>
        TryParse(text, out var version) ? version : throw new FormatException($"Invalid package version: '{text}'.");

    /// <summary>The version has a pre-release suffix</summary>
    public bool IsPrerelease => prerelease.Length > 0;

    /// <inheritdoc />
    public int CompareTo(PackageVersion other)
    {
        if (other is null)
        {
            return 1;
        }
        var length = Math.Max(numbers.Length, other.numbers.Length);
        for (var i = 0; i < length; i++)
        {
            var a = i < numbers.Length ? numbers[i] : BigInteger.Zero;
            var b = i < other.numbers.Length ? other.numbers[i] : BigInteger.Zero;
            var compare = a.CompareTo(b);
            if (compare != 0)
            {
                return compare;
            }
        }
        if (IsPrerelease != other.IsPrerelease)
        {
            return IsPrerelease ? -1 : 1;
        }
        for (var i = 0; i < Math.Min(prerelease.Length, other.prerelease.Length); i++)
        {
            var compare = CompareIdentifier(prerelease[i], other.prerelease[i]);
            if (compare != 0)
            {
                return compare;
            }
        }
        return prerelease.Length.CompareTo(other.prerelease.Length);
    }

    /// <summary>Numeric identifiers are lower than alphanumeric identifiers (SemVer 2, rule 11)</summary>
    private static int CompareIdentifier(string a, string b)
    {
        var aNumeric = a.All(char.IsAsciiDigit);
        var bNumeric = b.All(char.IsAsciiDigit);
        if (aNumeric && bNumeric)
        {
            return BigInteger.Parse(a, CultureInfo.InvariantCulture).CompareTo(BigInteger.Parse(b, CultureInfo.InvariantCulture));
        }
        if (aNumeric != bNumeric)
        {
            return aNumeric ? -1 : 1;
        }
        return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
    }

    /// <inheritdoc />
    public bool Equals(PackageVersion other) =>
        other is not null && CompareTo(other) == 0;

    /// <inheritdoc />
    public override bool Equals(object obj) =>
        obj is PackageVersion other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        // trailing zero parts and the case of the suffix do not change the order
        var hash = new HashCode();
        var length = numbers.Length;
        while (length > 0 && numbers[length - 1].IsZero)
        {
            length--;
        }
        for (var i = 0; i < length; i++)
        {
            hash.Add(numbers[i]);
        }
        foreach (var identifier in prerelease)
        {
            hash.Add(identifier.All(char.IsAsciiDigit)
                ? BigInteger.Parse(identifier, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)
                : identifier.ToLowerInvariant());
        }
        return hash.ToHashCode();
    }

    /// <summary>The version text as parsed</summary>
    public override string ToString() => text;
}
