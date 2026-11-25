using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Lex packages in the <c>lex</c> folder of a package store: list, select, verify, install and uninstall versions.
/// An installation extracts into a staging folder and becomes visible by one rename; the same version with a
/// different content hash is rejected; an installed version with the same content hash whose files differ is repaired.
/// </summary>
public sealed class LexPackageStore
{
    private readonly PackageLimits limits;

    /// <summary>
    /// Lex packages of a store with the default limits (<see cref="PackageLimits.Lex"/>)
    /// </summary>
    /// <param name="store">Package store</param>
    public LexPackageStore(PackageStore store) :
        this(store, PackageLimits.Lex)
    {
    }

    /// <summary>
    /// Lex packages of a store with custom limits
    /// </summary>
    /// <param name="store">Package store</param>
    /// <param name="limits">Limits for reading and installing packages</param>
    public LexPackageStore(PackageStore store, PackageLimits limits)
    {
        Store = store ?? throw new ArgumentNullException(nameof(store));
        this.limits = limits ?? throw new ArgumentNullException(nameof(limits));
    }

    /// <summary>The package store</summary>
    public PackageStore Store { get; }

    /// <summary>Called with the staging folder before it is renamed (tests)</summary>
    internal Action<string> BeforeCommit { get; set; }

    private string KindDirectory => Store.KindDirectory(PackageKind.Lex);

    /// <summary>
    /// Installed versions with their state; the files are not checked (<see cref="Verify"/>). A missing store is empty.
    /// </summary>
    /// <param name="packageId">Package identifier (ignoring case), null for all packages</param>
    /// <returns>Versions sorted by package identifier and version</returns>
    public IReadOnlyList<InstalledLexPackage> List(string packageId = null)
    {
        var result = new List<InstalledLexPackage>();
        foreach (var packageDirectory in PackageInstaller.PackageDirectories(KindDirectory, packageId))
        {
            var folder = Path.GetFileName(packageDirectory);
            var loaded = PackageInstaller.VersionDirectories(packageDirectory)
                .Select(x => InstalledVersionReader.Read(x, folder, LexNames.ManifestFileName, PackageKind.Lex, limits,
                    bytes => ParseManifest(bytes, limits)))
                .ToList();
            var defaultIndex = InstalledVersionReader.DefaultIndex(loaded.Select(x => (x.Version, x.State)).ToList());
            result.AddRange(loaded.Select((x, index) => Load(x, index == defaultIndex)));
        }
        return result;
    }

    /// <summary>
    /// Select an installed version
    /// </summary>
    /// <param name="packageId">Package identifier (ignoring case)</param>
    /// <param name="version">Version (by version order, <c>2026.1</c> equals <c>2026.1.0</c>), null for the default version</param>
    /// <returns>The version in any state, null when it is not installed or no version is in state <c>Ok</c></returns>
    public InstalledLexPackage Resolve(string packageId, string version = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packageId);
        return InstalledVersionReader.Select(List(packageId), x => x.Version, x => x.IsDefault, version);
    }

    /// <summary>
    /// Verify an installed version: every file against the manifest (size and hash), no unlisted files, no links,
    /// the content hash, the installation record, and every file against the snapshot of its satellite
    /// </summary>
    /// <param name="package">Installed version</param>
    /// <param name="includeEvidence">Check the evidence documents too; otherwise they are skipped</param>
    /// <returns>The problems; empty for a valid version</returns>
    public IReadOnlyList<string> Verify(InstalledLexPackage package, bool includeEvidence)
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

        var files = manifest.AllFiles().ToList();
        PackageInstaller.CheckFolder(package.Directory, null,
            files.Select(x => x.File.Path).ToHashSet(StringComparer.Ordinal),
            x => string.Equals(x, LexNames.ManifestFileName, StringComparison.Ordinal) ||
                 string.Equals(x, InstalledRecord.FileName, StringComparison.Ordinal) ||
                 LexNames.IsReserved(x),
            problems);
        foreach (var (file, kind, _) in files)
        {
            if (kind == LexFileKind.Evidence && !includeEvidence)
            {
                continue;
            }
            var problem = PackageInstaller.CheckFile(package.Directory, file, hash: true);
            if (problem != null)
            {
                problems.Add(problem);
            }
        }
        if (package.State == InstalledPackageState.Ok)
        {
            CheckContent(manifest, package.Directory, problems);
        }
        return problems.Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Install a package file. Rules: version not installed: <c>Installed</c>; same version, same content hash and
    /// evidence level: the installed files are verified (<see cref="Verify"/>, evidence documents at evidence level
    /// <c>evidence</c>), without difference <c>AlreadyInstalled</c> and nothing changes, with a difference
    /// <c>Repaired</c> (the version is replaced, the first difference is the first warning); same content hash, other
    /// evidence level: <c>Replaced</c>; same version with a different content hash: rejected; unreadable installation
    /// record: rejected.
    /// </summary>
    /// <param name="packageFile">Package file (<c>.lexpkg</c>)</param>
    /// <param name="tool">Installing tool for installed.json, e.g. <c>pecmd LexInstall 1.3.1</c>; default the library</param>
    /// <param name="source">Origin for installed.json: <c>file</c> or <c>download</c></param>
    /// <param name="dryRun">Check the package (all files read and hashed) without lock and installation</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <exception cref="PackageFormatException">The package is invalid, or the version is installed with different content</exception>
    /// <exception cref="PackageStoreException">The store is locked or the version is in use</exception>
    public Task<LexInstallResult> InstallAsync(string packageFile, string tool, string source, bool dryRun = false,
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
        PackageInstaller.Uninstall(Store, PackageKind.Lex, packageId, version);

    private LexInstallResult Install(string packageFile, string tool, string source, bool dryRun,
        CancellationToken cancellationToken)
    {
        using var archive = LexPackageArchive.Open(packageFile, limits);
        var manifest = archive.Manifest;
        if (!PackageJson.SameHash(manifest.ComputeContentHash(), manifest.ContentHash))
        {
            throw new PackageFormatException($"Package {Path.GetFileName(packageFile)}: the content hash differs from the manifest.",
                LexNames.ManifestFileName);
        }

        if (dryRun)
        {
            var problems = archive.Verify(cancellationToken);
            if (problems.Count > 0)
            {
                throw new PackageFormatException($"Package {Path.GetFileName(packageFile)} is invalid: {problems[0]}");
            }
            var plan = Plan(manifest);
            return new LexInstallResult
            {
                Outcome = PackageInstallOutcome.DryRun,
                ExpectedOutcome = plan.Outcome,
                Manifest = manifest,
                Directory = plan.Directory ?? Path.Combine(KindDirectory, manifest.PackageId, manifest.Version),
                Warnings = plan.Difference != null ? [plan.Difference] : []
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
                return new LexInstallResult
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
                Kind = PackageStore.KindName(PackageKind.Lex),
                PackageId = manifest.PackageId,
                Version = manifest.Version,
                Installed = PackageJson.Timestamp(DateTime.UtcNow),
                Tool = string.IsNullOrWhiteSpace(tool) ? $"PayrollEngine.Lex {LexPackageBuilder.LibraryVersion}" : tool,
                PackageFile = Path.GetFileName(packageFile),
                PackageSha256 = archive.Sha256,
                ContentHash = manifest.ContentHash,
                Evidence = LexNames.ToJson(manifest.Evidence),
                Source = source
            };
            var directory = PackageInstaller.Install(Store, PackageKind.Lex, manifest.PackageId, manifest.Version,
                Extractor(archive, cancellationToken), record,
                plan.Directory,
                BeforeCommit, cancellationToken);
            warnings.AddRange(Store.CleanUp());
            return new LexInstallResult
            {
                Outcome = plan.Outcome,
                Manifest = manifest,
                Directory = directory,
                Warnings = warnings
            };
        }
    }

    /// <summary>
    /// Expected outcome against the installed versions; the directory is the existing version folder, the
    /// difference the first problem of an installed version with the same content and evidence level
    /// </summary>
    private (PackageInstallOutcome Outcome, string Directory, string Difference) Plan(LexPackageManifest manifest)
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
        if (!string.Equals(record.Evidence, LexNames.ToJson(manifest.Evidence), StringComparison.Ordinal))
        {
            return (PackageInstallOutcome.Replaced, versionDirectory, null);
        }
        var installed = Load(InstalledVersionReader.Read(versionDirectory, Path.GetFileName(packageDirectory),
            LexNames.ManifestFileName, PackageKind.Lex, limits, bytes => ParseManifest(bytes, limits)), isDefault: false);
        var difference = Verify(installed, includeEvidence: manifest.Evidence == LexEvidenceLevel.Evidence).FirstOrDefault();
        return difference == null
            ? (PackageInstallOutcome.AlreadyInstalled, versionDirectory, null)
            : (PackageInstallOutcome.Repaired, versionDirectory, difference);
    }

    private static InstalledLexPackage Load(InstalledVersionReader.Loaded<LexPackageManifest> loaded, bool isDefault) =>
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
    /// Extraction into the staging folder; valid only while the archive is open
    /// </summary>
    private static Action<string> Extractor(LexPackageArchive archive, CancellationToken cancellationToken) =>
        staging => Extract(archive, staging, cancellationToken);

    private static void Extract(LexPackageArchive archive, string staging, CancellationToken cancellationToken)
    {
        var manifest = archive.Manifest;
        File.WriteAllBytes(PackageInstaller.TargetPath(staging, LexNames.ManifestFileName), archive.ManifestBytes);
        foreach (var (file, _, _) in manifest.AllFiles())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var target = PackageInstaller.TargetPath(staging, file.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var stream = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            archive.Reader.Copy(file, stream, cancellationToken);
        }

        var problems = new List<string>();
        CheckContent(manifest, staging, problems);
        if (problems.Count > 0)
        {
            throw new PackageFormatException($"Package {Path.GetFileName(archive.Path)} is invalid: {problems[0]}");
        }
    }

    /// <summary>
    /// Check the snapshots and lookup indexes of a version folder against the manifest
    /// </summary>
    private static void CheckContent(LexPackageManifest manifest, string directory, List<string> problems)
    {
        LexPackageRules.CheckSnapshots(manifest, satellite => LexPackageRules.ParseSnapshot(
            ReadFile(directory, satellite.Snapshot), satellite.Snapshot.Path), problems);
        foreach (var satellite in manifest.Satellites)
        {
            try
            {
                LexRegulationIndex.Parse(ReadFile(directory, satellite.Index));
            }
            catch (PackageFormatException exception)
            {
                problems.Add(exception.Message);
            }
        }
    }

    /// <summary>
    /// Read a file of a version folder; its hash must match the manifest
    /// </summary>
    /// <exception cref="PackageFormatException">The file is missing, not readable or differs</exception>
    internal static byte[] ReadFile(string directory, PackageFileEntry file)
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(PackageInstaller.TargetPath(directory, file.Path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new PackageFormatException($"File '{file.Path}' is not readable: {exception.Message}", file.Path);
        }
        if (bytes.LongLength != file.Size || !PackageJson.SameHash(Convert.ToHexStringLower(SHA256.HashData(bytes)), file.Sha256))
        {
            throw new PackageFormatException($"File '{file.Path}': content differs from the manifest.", file.Path);
        }
        return bytes;
    }

    private static InstalledVersionReader.ManifestValues<LexPackageManifest> ParseManifest(byte[] bytes, PackageLimits limits)
    {
        var manifest = LexPackageManifest.Parse(bytes, limits);
        return new(manifest, manifest.PackageId, manifest.Version, manifest.ContentHash, manifest.ComputeContentHash());
    }
}
