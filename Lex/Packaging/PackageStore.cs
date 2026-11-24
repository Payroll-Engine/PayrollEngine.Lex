using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Local package store: one folder per kind (<c>lex/</c>, <c>mcp/</c>) with one folder per package identifier and
/// version. Only the installation methods write to the store; all other consumers read. Folders starting with
/// <c>.</c> (lock, staging, trash, keys) are no packages. Opening a store creates nothing; the first
/// installation creates the folders.
/// </summary>
public sealed class PackageStore
{
    private const string LockFileName = ".lock";
    private const string StagingFolderName = ".staging";
    private const string TrashFolderName = ".trash";

    private PackageStore(string root)
    {
        Root = root;
    }

    /// <summary>Full path of the store folder</summary>
    public string Root { get; }

    /// <summary>Maximum time to wait for the store lock</summary>
    internal TimeSpan LockTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Folder of running installations</summary>
    internal string StagingDirectory => Path.Combine(Root, StagingFolderName);

    /// <summary>Folder of removed versions before they are deleted</summary>
    internal string TrashDirectory => Path.Combine(Root, TrashFolderName);

    /// <summary>
    /// Default store folder of the current user: <c>&lt;LocalApplicationData&gt;/PayrollEngine/packages</c>
    /// (Windows <c>%LOCALAPPDATA%\PayrollEngine\packages</c>, Linux <c>$XDG_DATA_HOME/PayrollEngine/packages</c> or
    /// <c>~/.local/share/PayrollEngine/packages</c>, macOS <c>~/Library/Application Support/PayrollEngine/packages</c>)
    /// </summary>
    public static string DefaultRoot() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify), "PayrollEngine", "packages");

    /// <summary>
    /// Why a folder is not permitted as package store: not fully qualified, a network (UNC) or device path,
    /// control characters, a real target (all links resolved) on a network path, and with
    /// <paramref name="rejectNetworkDrive"/> on Windows a network drive. The rule is a hurdle, not a guarantee:
    /// the integrity of the packages rests on their hashes.
    /// </summary>
    /// <param name="root">Store folder</param>
    /// <param name="rejectNetworkDrive">Reject a mapped network drive (Windows only)</param>
    /// <returns>The reason, null when the folder is permitted</returns>
    public static string ProblemOfRoot(string root, bool rejectNetworkDrive)
    {
        if (string.IsNullOrWhiteSpace(root))
        {
            return "no folder given";
        }
        if (root.Any(char.IsControl))
        {
            return "control character in path";
        }
        if (IsNetworkPath(root))
        {
            return "network and device paths are not permitted";
        }
        if (!Path.IsPathFullyQualified(root))
        {
            return "the path is not fully qualified";
        }
        string real;
        try
        {
            real = FileSystemLinks.RealPath(Path.GetFullPath(root));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return "the path cannot be resolved";
        }
        if (IsNetworkPath(real))
        {
            return "the folder resolves to a network path";
        }
        if (rejectNetworkDrive && OperatingSystem.IsWindows())
        {
            try
            {
                var drive = Path.GetPathRoot(real);
                if (!string.IsNullOrEmpty(drive) && new DriveInfo(drive).DriveType == DriveType.Network)
                {
                    return "network drives are not permitted";
                }
            }
            catch (ArgumentException)
            {
                return "the drive cannot be determined";
            }
        }
        return null;
    }

    /// <summary>
    /// Open a store; nothing is created
    /// </summary>
    /// <param name="root">Store folder</param>
    /// <param name="rejectNetworkDrive">Reject a mapped network drive (Windows only), used for server packages</param>
    /// <exception cref="PackageStoreException">The folder is not permitted (<see cref="ProblemOfRoot"/>)</exception>
    public static PackageStore Open(string root, bool rejectNetworkDrive = false)
    {
        var problem = ProblemOfRoot(root, rejectNetworkDrive);
        if (problem != null)
        {
            throw new PackageStoreException($"Package store '{root}' is not permitted: {problem}.");
        }
        return new PackageStore(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)));
    }

    /// <summary>
    /// Folder of a package kind: <c>lex</c> or <c>mcp</c> below the store folder
    /// </summary>
    /// <param name="kind">Package kind</param>
    public string KindDirectory(PackageKind kind) =>
        Path.Combine(Root, KindName(kind));

    /// <summary>Kind name used for the folder and in installed.json</summary>
    internal static string KindName(PackageKind kind) =>
        kind == PackageKind.Lex ? "lex" : "mcp";

    private static bool IsNetworkPath(string path) =>
        path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal) ||
        path.StartsWith(@"\/", StringComparison.Ordinal) || path.StartsWith(@"/\", StringComparison.Ordinal);

    /// <summary>
    /// Acquire the exclusive store lock; waits up to <see cref="LockTimeout"/>. Creates the store folder.
    /// </summary>
    /// <exception cref="PackageStoreException">The lock is held by another process</exception>
    internal IDisposable AcquireLock(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Root);
        var lockPath = Path.Combine(Root, LockFileName);
        var deadline = DateTime.UtcNow + LockTimeout;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (DateTime.UtcNow < deadline)
            {
                Thread.Sleep(200);
            }
            catch (IOException exception)
            {
                throw new PackageStoreException($"The package store '{Root}' is locked by another process.", exception);
            }
        }
    }

    /// <summary>
    /// Delete the leftovers of earlier runs in the staging and trash folders
    /// </summary>
    /// <returns>Problems while deleting; they do not stop the caller</returns>
    internal List<string> CleanUp()
    {
        var warnings = new List<string>();
        foreach (var folder in new[] { StagingDirectory, TrashDirectory })
        {
            if (!Directory.Exists(folder))
            {
                continue;
            }
            foreach (var entry in Directory.EnumerateFileSystemEntries(folder))
            {
                try
                {
                    DeleteEntry(entry);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    warnings.Add($"Cannot delete '{entry}': {exception.Message}");
                }
            }
        }
        return warnings;
    }

    /// <summary>
    /// Delete a file or folder; a link is removed without touching its target
    /// </summary>
    internal static void DeleteEntry(string path)
    {
        var info = new DirectoryInfo(path);
        if (info.Exists && !FileSystemLinks.IsLink(info))
        {
            info.Delete(recursive: true);
        }
        else if (info.Exists)
        {
            // a folder link: remove the link only
            info.Delete();
        }
        else if (File.Exists(path) || new FileInfo(path).LinkTarget != null)
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// New unique folder name below a store folder
    /// </summary>
    internal static string NewFolder(string parent) =>
        Path.Combine(parent, Guid.NewGuid().ToString("N"));
}
