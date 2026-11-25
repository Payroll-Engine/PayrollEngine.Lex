using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Server packages in the <c>mcp</c> folder of a package store: list, select, verify, install and uninstall versions.
/// The store must not be on a network drive. The same version with a different content hash is rejected; an
/// installed version with the same content hash whose files differ is repaired.
/// </summary>
public sealed class ServerPackageStore
{
    private readonly PackageLimits limits = PackageLimits.Server;

    /// <summary>
    /// Server packages of a store
    /// </summary>
    /// <param name="store">Package store, opened with <c>rejectNetworkDrive: true</c></param>
    /// <exception cref="PackageStoreException">The store folder is not permitted for server packages</exception>
    public ServerPackageStore(PackageStore store)
    {
        Store = store ?? throw new ArgumentNullException(nameof(store));
        var problem = PackageStore.ProblemOfRoot(store.Root, rejectNetworkDrive: true);
        if (problem != null)
        {
            throw new PackageStoreException($"Package store '{store.Root}' is not permitted: {problem}.");
        }
    }

    /// <summary>The package store</summary>
    public PackageStore Store { get; }

    /// <summary>Runtime identifier the packages must match (tests)</summary>
    internal string Platform { get; set; } = ServerPackageManifest.CurrentPlatform();

    /// <summary>Called with the staging folder before it is renamed (tests)</summary>
    internal Action<string> BeforeCommit { get; set; }

    private string KindDirectory => Store.KindDirectory(PackageKind.McpServer);

    /// <summary>
    /// Installed versions with their state; the files are not checked (<see cref="Verify"/>). A missing store is empty.
    /// </summary>
    /// <param name="packageId">Package identifier (ignoring case), null for all packages</param>
    /// <returns>Versions sorted by package identifier and version</returns>
    public IReadOnlyList<InstalledServerPackage> List(string packageId = null)
    {
        var result = new List<InstalledServerPackage>();
        foreach (var packageDirectory in PackageInstaller.PackageDirectories(KindDirectory, packageId))
        {
            var folder = Path.GetFileName(packageDirectory);
            var loaded = PackageInstaller.VersionDirectories(packageDirectory)
                .Select(x => InstalledVersionReader.Read(x, folder, ServerNames.ManifestFileName, PackageKind.McpServer,
                    limits, ParseManifest))
                .ToList();
            var defaultIndex = InstalledVersionReader.DefaultIndex(loaded.Select(x => (x.Version, x.State)).ToList());
            result.AddRange(loaded.Select((x, index) => Load(x, index == defaultIndex)));
        }
        return result;
    }

    private static InstalledServerPackage Load(InstalledVersionReader.Loaded<ServerPackageManifest> loaded, bool isDefault) =>
        new()
        {
            PackageId = loaded.PackageId,
            Version = loaded.Version,
            Directory = loaded.Directory,
            Manifest = loaded.Manifest,
            Record = loaded.Record,
            State = loaded.State,
            Reason = loaded.Reason,
            IsDefault = isDefault
        };

    /// <summary>
    /// Select an installed version
    /// </summary>
    /// <param name="packageId">Package identifier (ignoring case), null when exactly one package is installed</param>
    /// <param name="version">Version (by version order), null for the default version</param>
    /// <returns>The version in any state, null when it is not installed or no version is in state <c>Ok</c></returns>
    /// <exception cref="ArgumentException">No package identifier and several packages are installed</exception>
    public InstalledServerPackage Resolve(string packageId = null, string version = null)
    {
        var packages = List(packageId);
        if (packageId == null)
        {
            var ids = packages.Select(x => x.PackageId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (ids.Count > 1)
            {
                throw new ArgumentException($"Several server packages are installed ({string.Join(", ", ids)}); give the package identifier.",
                    nameof(packageId));
            }
        }
        return InstalledVersionReader.Select(packages, x => x.Version, x => x.IsDefault, version);
    }

    /// <summary>
    /// Verify an installed version: every file against the manifest (size and hash), no unlisted files, no links,
    /// the content hash and the installation record
    /// </summary>
    /// <param name="package">Installed version</param>
    /// <returns>The problems; empty for a valid version</returns>
    public IReadOnlyList<string> Verify(InstalledServerPackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        var problems = new List<string>();
        if (package.State != InstalledPackageState.Ok)
        {
            problems.Add(package.Reason);
        }
        var manifest = package.Manifest;
        if (manifest == null || !Directory.Exists(package.Directory))
        {
            return problems;
        }
        PackageInstaller.CheckFolder(package.Directory, null,
            manifest.Files.Select(x => x.Path).ToHashSet(StringComparer.Ordinal),
            x => string.Equals(x, ServerNames.ManifestFileName, StringComparison.Ordinal) ||
                 string.Equals(x, InstalledRecord.FileName, StringComparison.Ordinal) ||
                 ServerNames.IsReserved(x),
            problems);
        foreach (var file in manifest.Files)
        {
            var problem = PackageInstaller.CheckFile(package.Directory, file, hash: true);
            if (problem != null)
            {
                problems.Add(problem);
            }
        }
        return problems.Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Install a package file. The platform must match this machine; every profile must be present, readable and
    /// free of credentials. Version not installed: <c>Installed</c>; same version with the same content hash: the
    /// installed files are verified (<see cref="Verify"/>), without difference <c>AlreadyInstalled</c> and nothing
    /// changes, with a difference <c>Repaired</c> (the version is replaced, the first difference is the first
    /// warning); same version with a different content hash: rejected; unreadable installation record: rejected.
    /// </summary>
    /// <param name="packageFile">Package file (<c>.mcppkg</c>)</param>
    /// <param name="tool">Installing tool for installed.json, e.g. <c>pecmd McpInstall 1.3.1</c>; default the library</param>
    /// <param name="source">Origin for installed.json: <c>file</c> or <c>download</c></param>
    /// <param name="dryRun">Check the package (all files read and hashed) without lock and installation</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>The result; outcome <see cref="PackageInstallOutcome.DryRun"/> with the expected outcome for a dry run</returns>
    /// <exception cref="PackageFormatException">The package is invalid, does not match the platform, or the version
    /// is installed with different content</exception>
    /// <exception cref="PackageStoreException">The store is locked or the version is in use</exception>
    public Task<ServerInstallResult> InstallAsync(string packageFile, string tool, string source, bool dryRun = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packageFile);
        if (!string.Equals(source, InstalledRecord.SourceFile, StringComparison.Ordinal) &&
            !string.Equals(source, InstalledRecord.SourceDownload, StringComparison.Ordinal))
        {
            throw new ArgumentException($"Unknown source '{source}': {InstalledRecord.SourceFile} or {InstalledRecord.SourceDownload} expected.",
                nameof(source));
        }
        return Task.Run(() => Install(packageFile, tool, source, dryRun, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Remove installed versions: each version is moved to the trash folder, then deleted
    /// </summary>
    /// <param name="packageId">Package identifier (ignoring case)</param>
    /// <param name="version">Version, null for all versions</param>
    /// <returns>The removed versions; empty when nothing is installed</returns>
    /// <exception cref="PackageStoreException">The store is locked or a version is in use</exception>
    public IReadOnlyList<string> Uninstall(string packageId, string version = null) =>
        PackageInstaller.Uninstall(Store, PackageKind.McpServer, packageId, version);

    /// <summary>
    /// Open a server package file and check the manifest, the listed entries and the content hash
    /// </summary>
    /// <exception cref="PackageFormatException">The package violates a rule or a limit</exception>
    internal static (PackageArchiveReader Reader, ServerPackageManifest Manifest, byte[] ManifestBytes) OpenPackage(
        string packageFile, PackageLimits limits)
    {
        var reader = PackageArchiveReader.Open(packageFile, limits);
        try
        {
            var bytes = reader.ReadSmall(ServerNames.ManifestFileName, limits.MaxManifestBytes);
            var manifest = ServerPackageManifest.Parse(bytes, limits);
            reader.CheckListed(manifest.Files, ServerNames.ManifestFileName, ServerNames.IsReserved);
            if (!PackageJson.SameHash(manifest.ComputeContentHash(), manifest.ContentHash))
            {
                throw new PackageFormatException($"Package {Path.GetFileName(packageFile)}: the content hash differs from the manifest.",
                    ServerNames.ManifestFileName);
            }
            return (reader, manifest, bytes);
        }
        catch
        {
            reader.Dispose();
            throw;
        }
    }

    private ServerInstallResult Install(string packageFile, string tool, string source, bool dryRun,
        CancellationToken cancellationToken)
    {
        var (reader, manifest, manifestBytes) = OpenPackage(packageFile, limits);
        using (reader)
        {
            if (!string.Equals(manifest.Platform, Platform, StringComparison.Ordinal))
            {
                throw new PackageFormatException(
                    $"Package platform {manifest.Platform} does not match this machine ({Platform ?? "unknown"}).",
                    ServerNames.ManifestFileName);
            }
            CheckProfiles(reader, manifest);

            if (dryRun)
            {
                foreach (var file in manifest.Files)
                {
                    reader.Copy(file, null, cancellationToken);
                }
                var dryRunPlan = Plan(manifest);
                return new ServerInstallResult
                {
                    Outcome = PackageInstallOutcome.DryRun,
                    ExpectedOutcome = dryRunPlan.Outcome,
                    Manifest = manifest,
                    Directory = dryRunPlan.Directory ?? Path.Combine(KindDirectory, manifest.PackageId, manifest.Version),
                    Warnings = dryRunPlan.Difference != null ? [dryRunPlan.Difference] : []
                };
            }

            using (Store.AcquireLock(cancellationToken))
            {
                var cleanUpWarnings = Store.CleanUp();
                var plan = Plan(manifest);
                var warnings = plan.Difference != null ? [plan.Difference] : new List<string>();
                warnings.AddRange(cleanUpWarnings);
                if (plan.Outcome == PackageInstallOutcome.AlreadyInstalled)
                {
                    return new ServerInstallResult
                    {
                        Outcome = plan.Outcome,
                        Manifest = manifest,
                        Directory = plan.Directory,
                        Warnings = warnings
                    };
                }
                var record = new InstalledRecord
                {
                    Schema = PackageJson.SchemaVersion,
                    Kind = PackageStore.KindName(PackageKind.McpServer),
                    PackageId = manifest.PackageId,
                    Version = manifest.Version,
                    Installed = PackageJson.Timestamp(DateTime.UtcNow),
                    Tool = string.IsNullOrWhiteSpace(tool) ? $"PayrollEngine.Lex {LexPackageBuilder.LibraryVersion}" : tool,
                    PackageFile = Path.GetFileName(packageFile),
                    PackageSha256 = reader.Sha256,
                    ContentHash = manifest.ContentHash,
                    Platform = manifest.Platform,
                    Source = source
                };
                var directory = PackageInstaller.Install(Store, PackageKind.McpServer, manifest.PackageId, manifest.Version,
                    staging => Extract(reader, manifest, manifestBytes, staging, cancellationToken), record,
                    plan.Directory, BeforeCommit, cancellationToken);
                warnings.AddRange(Store.CleanUp());
                return new ServerInstallResult
                {
                    Outcome = plan.Outcome,
                    Manifest = manifest,
                    Directory = directory,
                    Warnings = warnings
                };
            }
        }
    }

    private static void CheckProfiles(PackageArchiveReader reader, ServerPackageManifest manifest)
    {
        foreach (var entry in manifest.Profiles)
        {
            var file = manifest.Files.First(x => string.Equals(x.Path, entry.File, StringComparison.Ordinal));
            var bytes = reader.ReadFile(file);
            var profile = ServerProfile.Parse(bytes, entry.File);
            if (!string.Equals(profile.Name, entry.Name, StringComparison.Ordinal))
            {
                throw new PackageFormatException($"Profile {entry.File}: name '{profile.Name}' differs from the manifest ('{entry.Name}').",
                    entry.File);
            }
            using var document = PackageJson.Parse(bytes, entry.File);
            var finding = CredentialScanner.ScanJson(document.RootElement).FirstOrDefault();
            if (finding.Finding != null)
            {
                throw new PackageFormatException($"Profile {entry.File}: {finding.Finding} at {finding.Path}.", entry.File);
            }
        }
    }

    /// <summary>
    /// Expected outcome against the installed versions; the directory is the existing version folder, the
    /// difference the first problem of an installed version with the same content
    /// </summary>
    private (PackageInstallOutcome Outcome, string Directory, string Difference) Plan(ServerPackageManifest manifest)
    {
        var packageDirectory = PackageInstaller.FindPackageDirectory(KindDirectory, manifest.PackageId);
        var versionDirectory = PackageInstaller.FindVersionDirectory(packageDirectory, manifest.Version);
        if (versionDirectory == null)
        {
            return (PackageInstallOutcome.Installed, null, null);
        }
        var recordPath = Path.Combine(versionDirectory, InstalledRecord.FileName);
        if (!File.Exists(recordPath))
        {
            // leftover without installation record: not installed
            return (PackageInstallOutcome.Installed, versionDirectory, null);
        }
        InstalledRecord record;
        try
        {
            record = InstalledRecord.Parse(File.ReadAllBytes(recordPath));
        }
        catch (Exception exception) when (exception is PackageFormatException or IOException or UnauthorizedAccessException)
        {
            throw new PackageFormatException(
                $"Version {manifest.Version} of {manifest.PackageId} has an unreadable installation record; uninstall it first.");
        }
        if (!PackageJson.SameHash(record.ContentHash, manifest.ContentHash))
        {
            throw new PackageFormatException($"Version {manifest.Version} of {manifest.PackageId} is installed with different content.");
        }
        var installed = Load(InstalledVersionReader.Read(versionDirectory, Path.GetFileName(packageDirectory),
            ServerNames.ManifestFileName, PackageKind.McpServer, limits, ParseManifest), isDefault: false);
        var difference = Verify(installed).FirstOrDefault();
        return difference == null
            ? (PackageInstallOutcome.AlreadyInstalled, versionDirectory, null)
            : (PackageInstallOutcome.Repaired, versionDirectory, difference);
    }

    private static void Extract(PackageArchiveReader reader, ServerPackageManifest manifest, byte[] manifestBytes,
        string staging, CancellationToken cancellationToken)
    {
        File.WriteAllBytes(PackageInstaller.TargetPath(staging, ServerNames.ManifestFileName), manifestBytes);
        foreach (var file in manifest.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var target = PackageInstaller.TargetPath(staging, file.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using (var stream = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                reader.Copy(file, stream, cancellationToken);
            }
            if (!OperatingSystem.IsWindows() && string.Equals(file.Path, manifest.EntryPoint, StringComparison.Ordinal))
            {
                File.SetUnixFileMode(target, File.GetUnixFileMode(target) |
                                             UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
            }
        }
    }

    private static InstalledVersionReader.ManifestValues<ServerPackageManifest> ParseManifest(byte[] bytes)
    {
        var manifest = ServerPackageManifest.Parse(bytes);
        return new(manifest, manifest.PackageId, manifest.Version, manifest.ContentHash, manifest.ComputeContentHash());
    }
}
