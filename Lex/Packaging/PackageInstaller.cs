using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Mechanics shared by the lex and server package stores: finding package and version folders, extracting into a
/// staging folder, committing by one rename and removing versions through the trash folder. The caller holds the
/// store lock.
/// </summary>
internal static class PackageInstaller
{
    /// <summary>Maximum length of an absolute target path on Windows</summary>
    private const int MaxWindowsPath = 259;

    /// <summary>
    /// Folder of a package identifier below a kind folder (ignoring case), null when none exists
    /// </summary>
    internal static string FindPackageDirectory(string kindDirectory, string packageId)
    {
        if (!Directory.Exists(kindDirectory))
        {
            return null;
        }
        return Directory.EnumerateDirectories(kindDirectory)
            .FirstOrDefault(x => string.Equals(Path.GetFileName(x), packageId, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Folder of a version below a package folder (by version order, e.g. 2026.1 equals 2026.1.0), null when none exists
    /// </summary>
    internal static string FindVersionDirectory(string packageDirectory, string version)
    {
        if (packageDirectory == null || !Directory.Exists(packageDirectory) || !PackageVersion.TryParse(version, out var wanted))
        {
            return null;
        }
        return Directory.EnumerateDirectories(packageDirectory)
            .FirstOrDefault(x => PackageVersion.TryParse(Path.GetFileName(x), out var found) && found.Equals(wanted));
    }

    /// <summary>
    /// Package folders below a kind folder, without folders starting with a dot
    /// </summary>
    internal static IEnumerable<string> PackageDirectories(string kindDirectory, string packageId) =>
        !Directory.Exists(kindDirectory)
            ? []
            : Directory.EnumerateDirectories(kindDirectory)
                .Where(x => !Path.GetFileName(x).StartsWith('.'))
                .Where(x => packageId == null || string.Equals(Path.GetFileName(x), packageId, StringComparison.OrdinalIgnoreCase))
                .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Version folders below a package folder, without folders starting with a dot, by version
    /// </summary>
    internal static IEnumerable<string> VersionDirectories(string packageDirectory) =>
        Directory.EnumerateDirectories(packageDirectory)
            .Where(x => !Path.GetFileName(x).StartsWith('.'))
            .Select(x => (Path: x, Version: PackageVersion.TryParse(Path.GetFileName(x), out var version) ? version : null))
            .OrderBy(x => x.Version == null ? 1 : 0)
            .ThenBy(x => x.Version)
            .ThenBy(x => x.Path, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.Path);

    /// <summary>
    /// Target path of a package file in a folder; the path must stay in the folder and, on Windows, below the
    /// path length limit
    /// </summary>
    /// <exception cref="PackageFormatException">The path leaves the folder or is too long</exception>
    internal static string TargetPath(string directory, string relativePath)
    {
        var full = Path.GetFullPath(Path.Combine(directory, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        var prefix = Path.EndsInDirectorySeparator(directory) ? directory : directory + Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            throw new PackageFormatException($"File '{relativePath}' leaves the installation folder.", relativePath);
        }
        if (OperatingSystem.IsWindows() && full.Length > MaxWindowsPath)
        {
            throw new PackageFormatException($"File '{relativePath}': the installation path is longer than {MaxWindowsPath} characters.",
                relativePath);
        }
        return full;
    }

    /// <summary>
    /// Extract into a new staging folder, write the installation record, then commit by renaming the staging folder
    /// to the version folder. A version to replace is moved to the trash first and moved back when the commit fails.
    /// The staging folder is deleted in any case.
    /// </summary>
    /// <param name="store">Package store, locked by the caller</param>
    /// <param name="kind">Package kind</param>
    /// <param name="packageId">Package identifier from the manifest</param>
    /// <param name="version">Version from the manifest</param>
    /// <param name="extract">Writes and checks all package files below the staging folder</param>
    /// <param name="record">Installation record, written last</param>
    /// <param name="replaceDirectory">Existing version folder to replace, null for none</param>
    /// <param name="beforeCommit">Called with the staging folder before the rename (tests)</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>The version folder</returns>
    internal static string Install(PackageStore store, PackageKind kind, string packageId, string version,
        Action<string> extract, InstalledRecord record, string replaceDirectory, Action<string> beforeCommit,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(store.StagingDirectory);
        var staging = PackageStore.NewFolder(store.StagingDirectory);
        Directory.CreateDirectory(staging);
        try
        {
            extract(staging);
            cancellationToken.ThrowIfCancellationRequested();
            File.WriteAllBytes(Path.Combine(staging, InstalledRecord.FileName), record.ToBytes());
            beforeCommit?.Invoke(staging);
            cancellationToken.ThrowIfCancellationRequested();

            var kindDirectory = store.KindDirectory(kind);
            Directory.CreateDirectory(kindDirectory);
            var packageDirectory = FindPackageDirectory(kindDirectory, packageId) ?? Path.Combine(kindDirectory, packageId);
            Directory.CreateDirectory(packageDirectory);
            var target = replaceDirectory ?? Path.Combine(packageDirectory, version);
            if (replaceDirectory == null)
            {
                Move(staging, target, packageId, version);
                return target;
            }

            Directory.CreateDirectory(store.TrashDirectory);
            var trash = PackageStore.NewFolder(store.TrashDirectory);
            Move(replaceDirectory, trash, packageId, version);
            try
            {
                Move(staging, target, packageId, version);
            }
            catch
            {
                Restore(trash, replaceDirectory, packageId, version);
                throw;
            }
            return target;
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                try
                {
                    PackageStore.DeleteEntry(staging);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // removed by the next run
                }
            }
        }
    }

    /// <summary>
    /// Move the replaced version back from the trash after a failed commit
    /// </summary>
    /// <exception cref="PackageStoreException">The version cannot be moved back; it is no longer installed</exception>
    private static void Restore(string trash, string directory, string packageId, string version)
    {
        try
        {
            Directory.Move(trash, directory);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new PackageStoreException(
                $"Version {version} of {packageId} could not be replaced, and the previous installation could not be restored; " +
                $"install the package again: {exception.Message}", exception);
        }
    }

    /// <summary>
    /// Remove versions of a package: each version is moved to the trash, then deleted; an empty package folder is
    /// removed. The versions are determined while the lock is held.
    /// </summary>
    /// <param name="store">Package store</param>
    /// <param name="kind">Package kind</param>
    /// <param name="packageId">Package identifier</param>
    /// <param name="version">Version, null for all versions</param>
    /// <returns>The removed versions; empty when nothing is installed</returns>
    /// <exception cref="PackageStoreException">The lock is held or a version is in use</exception>
    internal static List<string> Uninstall(PackageStore store, PackageKind kind, string packageId, string version)
    {
        var removed = new List<string>();
        if (string.IsNullOrWhiteSpace(packageId) || FindVersions(store, kind, packageId, version).Versions.Count == 0)
        {
            return removed;
        }

        using (store.AcquireLock(CancellationToken.None))
        {
            store.CleanUp();
            var (packageDirectory, versions) = FindVersions(store, kind, packageId, version);
            if (versions.Count == 0)
            {
                return removed;
            }
            Directory.CreateDirectory(store.TrashDirectory);
            foreach (var directory in versions)
            {
                var name = Path.GetFileName(directory);
                Move(directory, PackageStore.NewFolder(store.TrashDirectory), packageId, name);
                removed.Add(name);
            }
            if (!Directory.EnumerateFileSystemEntries(packageDirectory).Any())
            {
                Directory.Delete(packageDirectory);
            }
            store.CleanUp();
        }
        return removed;
    }

    /// <summary>
    /// Package folder and version folders of a package; all versions when <paramref name="version"/> is null
    /// </summary>
    private static (string PackageDirectory, List<string> Versions) FindVersions(PackageStore store, PackageKind kind,
        string packageId, string version)
    {
        var packageDirectory = FindPackageDirectory(store.KindDirectory(kind), packageId);
        if (packageDirectory == null)
        {
            return (null, []);
        }
        var versions = version == null
            ? VersionDirectories(packageDirectory).ToList()
            : new[] { FindVersionDirectory(packageDirectory, version) }.Where(x => x != null).ToList();
        return (packageDirectory, versions);
    }

    private static void Move(string source, string target, string packageId, string version)
    {
        try
        {
            Directory.Move(source, target);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new PackageStoreException($"Version {version} of {packageId} is in use: {exception.Message}", exception);
        }
    }

    /// <summary>
    /// Files below a folder that are links, and files not listed (relative paths with forward slashes)
    /// </summary>
    internal static void CheckFolder(string directory, IEnumerable<string> folders, ISet<string> listed,
        Func<string, bool> isIgnored, List<string> problems)
    {
        var root = new DirectoryInfo(directory);
        if (FileSystemLinks.IsLink(root))
        {
            problems.Add("The version folder is a link.");
            return;
        }
        var pending = new Stack<DirectoryInfo>(folders == null
            ? [root]
            : folders.Select(x => new DirectoryInfo(Path.Combine(directory, x))).Where(x => x.Exists));
        while (pending.Count > 0)
        {
            var folder = pending.Pop();
            if (FileSystemLinks.IsLink(folder))
            {
                problems.Add($"Folder '{Relative(root, folder)}' is a link.");
                continue;
            }
            foreach (var file in folder.EnumerateFiles())
            {
                CheckEntry(root, file, listed, isIgnored, problems);
            }
            foreach (var child in folder.EnumerateDirectories())
            {
                pending.Push(child);
            }
        }
    }

    private static void CheckEntry(DirectoryInfo root, FileInfo file, ISet<string> listed, Func<string, bool> isIgnored,
        List<string> problems)
    {
        var relative = Relative(root, file);
        if (FileSystemLinks.IsLink(file))
        {
            problems.Add($"File '{relative}' is a link.");
        }
        else if (!listed.Contains(relative) && !isIgnored(relative))
        {
            problems.Add($"File '{relative}' is not listed in the manifest.");
        }
    }

    private static string Relative(DirectoryInfo root, FileSystemInfo info) =>
        Path.GetRelativePath(root.FullName, info.FullName).Replace(Path.DirectorySeparatorChar, '/');

    /// <summary>
    /// Check an installed file against its manifest entry: present, no link, same size, and with
    /// <paramref name="hash"/> the same SHA-256
    /// </summary>
    internal static string CheckFile(string directory, PackageFileEntry file, bool hash)
    {
        string path;
        try
        {
            path = TargetPath(directory, file.Path);
        }
        catch (PackageFormatException exception)
        {
            return exception.Message;
        }
        var info = new FileInfo(path);
        if (!info.Exists)
        {
            return $"File '{file.Path}' is missing.";
        }
        if (FileSystemLinks.IsLink(info))
        {
            return $"File '{file.Path}' is a link.";
        }
        if (info.Length != file.Size)
        {
            return $"File '{file.Path}': size differs from the manifest.";
        }
        if (hash && !PackageJson.SameHash(ContentHash.FileHash(path), file.Sha256))
        {
            return $"File '{file.Path}': content differs from the manifest (sha256).";
        }
        return null;
    }
}
