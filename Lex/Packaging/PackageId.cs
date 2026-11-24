using System;
using System.Text.RegularExpressions;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Rules of a package identifier: letters, digits, <c>.</c>, <c>_</c> and <c>-</c>, starting with a letter or digit,
/// at most 128 characters, no trailing <c>.</c> and no <c>..</c>. Identifiers are compared ignoring case.
/// </summary>
public static partial class PackageId
{
    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();

    /// <summary>
    /// Test a package identifier
    /// </summary>
    /// <param name="packageId">Package identifier</param>
    /// <returns>True for a valid identifier</returns>
    public static bool IsValid(string packageId) =>
        !string.IsNullOrEmpty(packageId) &&
        IdPattern().IsMatch(packageId) &&
        !packageId.EndsWith('.') &&
        !packageId.Contains("..", StringComparison.Ordinal);
}
