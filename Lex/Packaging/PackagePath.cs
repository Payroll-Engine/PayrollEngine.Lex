using System;
using System.Globalization;
using System.Linq;
using System.Text;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Rule for paths inside packages and package manifests: relative to the package root, separator <c>/</c> only,
/// no <c>\</c>, no leading <c>/</c>, no drive, no <c>.</c> or <c>..</c> segment, no empty segment, no control or
/// format characters (Unicode categories <c>Cc</c> and <c>Cf</c>, e.g. direction marks and zero-width characters),
/// none of <c>: * ? " &lt; &gt; |</c>, no segment of dots or spaces only, no segment ending with a dot or a space,
/// no Windows device name (also with extension). The rule applies on all platforms, so a package installs alike
/// everywhere.
/// </summary>
public static class PackagePath
{
    private static readonly char[] InvalidCharacters = [':', '*', '?', '"', '<', '>', '|'];

    private static readonly string[] DeviceNames =
    [
        "CON", "PRN", "AUX", "NUL",
        "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    ];

    /// <summary>
    /// Why a relative path is not permitted, with the limits of a lex package (200 characters per path,
    /// 128 per segment)
    /// </summary>
    /// <param name="relativePath">Relative path</param>
    /// <returns>The reason, null for a valid path</returns>
    public static string Problem(string relativePath) =>
        Problem(relativePath, PackageLimits.Lex.MaxPathLength, PackageLimits.Lex.MaxSegmentLength);

    /// <summary>
    /// Why a relative path is not permitted
    /// </summary>
    internal static string Problem(string relativePath, int maxPathLength, int maxSegmentLength)
    {
        if (string.IsNullOrEmpty(relativePath))
        {
            return "empty path";
        }
        if (relativePath.Contains('\\'))
        {
            return "backslash in path";
        }
        if (relativePath.StartsWith('/'))
        {
            return "absolute path";
        }
        if (relativePath.Length >= 2 && char.IsAsciiLetter(relativePath[0]) && relativePath[1] == ':')
        {
            return "drive in path";
        }
        if (HasControlOrFormat(relativePath))
        {
            return "control or format character in path";
        }
        if (relativePath.Length > maxPathLength)
        {
            return $"path longer than {maxPathLength} characters";
        }
        foreach (var segment in relativePath.Split('/'))
        {
            var problem = SegmentProblem(segment, maxSegmentLength);
            if (problem != null)
            {
                return problem;
            }
        }
        return null;
    }

    /// <summary>
    /// Why a single path segment (file or folder name) is not permitted, null for a valid segment
    /// </summary>
    internal static string SegmentProblem(string segment, int maxSegmentLength = 128)
    {
        if (string.IsNullOrEmpty(segment))
        {
            return "empty path segment";
        }
        if (segment is "." or "..")
        {
            return $"path segment '{segment}'";
        }
        if (segment.Contains('/') || segment.Contains('\\'))
        {
            return "separator in name";
        }
        if (HasControlOrFormat(segment))
        {
            return "control or format character in path";
        }
        if (segment.IndexOfAny(InvalidCharacters) >= 0)
        {
            return $"invalid character in path segment '{segment}'";
        }
        if (segment.All(x => x is '.' or ' '))
        {
            return $"path segment '{segment}' of dots or spaces only";
        }
        if (segment.EndsWith('.') || segment.EndsWith(' '))
        {
            return $"path segment '{segment}' ends with a dot or a space";
        }
        if (segment.Length > maxSegmentLength)
        {
            return $"path segment longer than {maxSegmentLength} characters";
        }
        var stem = segment.Split('.')[0].TrimEnd(' ');
        if (DeviceNames.Any(x => string.Equals(x, stem, StringComparison.OrdinalIgnoreCase)))
        {
            return $"device name '{segment}'";
        }
        return null;
    }

    /// <summary>A control or format character, also outside the basic multilingual plane</summary>
    private static bool HasControlOrFormat(string text) =>
        text.EnumerateRunes().Any(x => Rune.GetUnicodeCategory(x) is UnicodeCategory.Control or UnicodeCategory.Format);
}
