using System;
using System.IO;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Detection and resolution of symbolic links and reparse points
/// </summary>
internal static class FileSystemLinks
{
    private const int MaxLinkDepth = 32;

    /// <summary>
    /// The file or folder is a symbolic link, junction or other reparse point
    /// </summary>
    internal static bool IsLink(FileSystemInfo info) =>
        info.LinkTarget != null || info.Attributes.HasFlag(FileAttributes.ReparsePoint);

    /// <summary>
    /// Full path with every link in the path resolved to its final target; segments that do not exist are kept
    /// </summary>
    /// <exception cref="IOException">Link cycle or too many levels of links</exception>
    internal static string RealPath(string fullPath) => RealPath(fullPath, 0);

    // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
    private static string RealPath(string fullPath, int depth)
    {
        if (depth > MaxLinkDepth)
        {
            throw new IOException($"Too many levels of links: {fullPath}");
        }
        var root = Path.GetPathRoot(fullPath) ?? string.Empty;
        var current = root;
        var segments = fullPath[root.Length..].Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        foreach (var segment in segments)
        {
            current = Path.Combine(current, segment);
            FileSystemInfo info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            if (!info.Exists || info.LinkTarget == null)
            {
                continue;
            }
            var target = info.ResolveLinkTarget(returnFinalTarget: true);
            current = target == null ? current : RealPath(Path.GetFullPath(target.FullName), depth + 1);
        }
        return current;
    }
}
