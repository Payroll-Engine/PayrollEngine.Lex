using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Writes a lex package from a declaration: checks every satellite (snapshot present and current, no open entries,
/// files complete, no links, paths, limits, no credentials), builds the lookup index and the manifest and writes the archive
/// deterministically. All findings are collected; a declaration with a finding writes nothing.
/// </summary>
public static class LexPackageBuilder
{
    private const string DefaultOutputFolder = "nupkgs";
    private const string RegulationPackageFileName = "regulation-package.json";
    private const string LexManifestFileName = "lex.json";

    internal static readonly string LibraryVersion =
        typeof(LexPackageBuilder).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

    /// <summary>
    /// Check a declaration and write its package
    /// </summary>
    /// <param name="options">Pack options</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>The result with all findings, the manifest and the package file</returns>
    public static Task<LexPackResult> PackAsync(LexPackOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.DeclarationPath);
        return Task.Run(() => Pack(options, cancellationToken), cancellationToken);
    }

    /// <summary>Work state of one satellite</summary>
    private sealed class SatelliteWork
    {
        internal string Name { get; init; }
        internal Snapshot Snapshot { get; set; }
        internal byte[] SnapshotBytes { get; set; }
        internal byte[] IndexBytes { get; set; }
        internal string RegulationName { get; set; }
        internal DateTime Created { get; set; }
        internal List<(string Name, string LocalPath, string Sha256, long Size, LexFileKind Kind)> Files { get; } = [];
        internal List<LexOmittedFile> Omitted { get; } = [];
    }

    private static LexPackResult Pack(LexPackOptions options, CancellationToken cancellationToken)
    {
        var limits = options.Limits ?? PackageLimits.Lex;
        var findings = new List<LexPackFinding>();
        var notices = new List<string>();
        var snapshots = new Dictionary<string, Snapshot>(StringComparer.OrdinalIgnoreCase);

        void Find(LexPackRule rule, string satellite, string subject, string message) =>
            findings.Add(new LexPackFinding { Rule = rule, Satellite = satellite, Subject = subject, Message = message });

        LexPackResult Rejected(string packagePath = null) => new()
        {
            Findings = findings, Notices = notices, Snapshots = snapshots, PackagePath = packagePath
        };

        var declarationPath = Path.GetFullPath(options.DeclarationPath);
        var declaration = LexPackageDeclaration.TryRead(declarationPath, out var problems);
        if (declaration == null)
        {
            foreach (var problem in problems)
            {
                Find(LexPackRule.Declaration, null, LexNames.ManifestFileName, problem);
            }
            return Rejected();
        }

        var baseDirectory = Path.GetDirectoryName(declarationPath)!;
        var evidence = options.Evidence ?? declaration.Evidence;
        var outputDirectory = string.IsNullOrWhiteSpace(options.OutputDirectory)
            ? Path.Combine(baseDirectory, DefaultOutputFolder)
            : Path.GetFullPath(options.OutputDirectory);
        var packagePath = Path.Combine(outputDirectory, $"{declaration.PackageId}.{declaration.Version}{LexNames.Extension}");

        // base regulation
        var regulationReference = declaration.Regulation ?? RegulationPackageFileName;
        var regulation = ReadRegulationPackage(Resolve(baseDirectory, regulationReference), out var regulationProblem);
        if (regulationProblem != null)
        {
            Find(LexPackRule.Regulation, null, regulationReference, regulationProblem);
        }

        // omitted files apply to evidence level evidence only
        var omitted = new List<LexOmittedDeclaration>();
        if (evidence == LexEvidenceLevel.Snapshot)
        {
            if (declaration.OmittedFiles.Count > 0)
            {
                notices.Add("omittedFiles is ignored for evidence level snapshot: evidence documents are never packed.");
            }
        }
        else
        {
            foreach (var entry in declaration.OmittedFiles)
            {
                if (string.IsNullOrWhiteSpace(entry.Satellite) ||
                    !declaration.Satellites.Contains(entry.Satellite, StringComparer.OrdinalIgnoreCase))
                {
                    Find(LexPackRule.OmittedInvalid, entry.Satellite, entry.FileName, "unknown satellite");
                    continue;
                }
                if (string.IsNullOrWhiteSpace(entry.FileName))
                {
                    Find(LexPackRule.OmittedInvalid, entry.Satellite, null, "no file name");
                    continue;
                }
                if (string.IsNullOrWhiteSpace(entry.Reason))
                {
                    Find(LexPackRule.OmittedInvalid, entry.Satellite, entry.FileName, "no reason");
                    continue;
                }
                omitted.Add(entry);
            }
        }

        // satellites
        var satelliteRoot = Resolve(baseDirectory, declaration.SatelliteRoot ?? "..");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var works = new List<SatelliteWork>();
        foreach (var name in declaration.Satellites)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!names.Add(name))
            {
                Find(LexPackRule.Duplicate, name, name, "the satellite is declared more than once");
                continue;
            }
            var segmentProblem = PackagePath.SegmentProblem(name, limits.MaxSegmentLength);
            if (segmentProblem != null)
            {
                Find(LexPackRule.Path, name, name, segmentProblem);
                continue;
            }
            var work = ReadSatellite(Path.Combine(satelliteRoot, name), name, evidence,
                omitted.Where(x => string.Equals(x.Satellite, name, StringComparison.OrdinalIgnoreCase)).ToList(),
                limits, Find);
            if (work?.Snapshot != null)
            {
                snapshots[name] = work.Snapshot;
            }
            if (work != null)
            {
                works.Add(work);
            }
        }

        foreach (var group in works.Where(x => x.Snapshot != null)
                     .GroupBy(x => (x.Snapshot.Authority, x.Snapshot.Regulation, x.Snapshot.ValidFrom)).Where(x => x.Count() > 1))
        {
            Find(LexPackRule.Duplicate, group.Last().Name, string.Join(", ", group.Select(x => x.Name)),
                $"same authority, regulation and validFrom ({group.Key.Authority}, {group.Key.Regulation}, {group.Key.ValidFrom})");
        }

        // license
        PackageFileEntry licenseEntry = null;
        string licensePath = null;
        if (declaration.License != null)
        {
            licensePath = Resolve(baseDirectory, declaration.License);
            if (IsLink(new FileInfo(licensePath)))
            {
                Find(LexPackRule.Path, null, declaration.License, "the license file is a link");
            }
            else if (!File.Exists(licensePath))
            {
                Find(LexPackRule.Declaration, null, declaration.License, "license file not found");
            }
            else
            {
                licenseEntry = new PackageFileEntry
                {
                    Path = LexNames.LicenseFileName,
                    Sha256 = ContentHash.FileHash(licensePath),
                    Size = new FileInfo(licensePath).Length
                };
            }
        }

        // limits of the whole package
        var entryCount = 1 + (licenseEntry != null ? 1 : 0) + works.Sum(x => 2 + x.Files.Count);
        if (entryCount > limits.MaxEntries)
        {
            Find(LexPackRule.Limit, null, null, $"{entryCount} entries, more than {limits.MaxEntries}");
        }
        var totalSize = (licenseEntry?.Size ?? 0) +
                        works.Sum(x => (x.SnapshotBytes?.LongLength ?? 0) + (x.IndexBytes?.LongLength ?? 0) + x.Files.Sum(f => f.Size));
        if (totalSize > limits.MaxTotalBytes)
        {
            Find(LexPackRule.Limit, null, null, $"{totalSize} bytes uncompressed, more than {limits.MaxTotalBytes}");
        }
        if (File.Exists(packagePath))
        {
            Find(LexPackRule.VersionExists, null, Path.GetFileName(packagePath),
                "the package file exists already; published versions are immutable");
        }
        if (findings.Count > 0 || works.Count == 0)
        {
            return Rejected(packagePath);
        }

        var manifest = BuildManifest(declaration, evidence, regulation, works, licenseEntry,
            string.IsNullOrWhiteSpace(options.Tool) ? $"PayrollEngine.Lex {LibraryVersion}" : options.Tool);
        var manifestBytes = manifest.ToBytes();
        if (manifestBytes.LongLength > limits.MaxManifestBytes)
        {
            Find(LexPackRule.Limit, null, LexNames.ManifestFileName, $"manifest larger than {limits.MaxManifestBytes} bytes");
            return Rejected(packagePath);
        }
        if (options.DryRun)
        {
            return new LexPackResult
            {
                Findings = findings, Notices = notices, Snapshots = snapshots, Manifest = manifest, PackagePath = packagePath
            };
        }

        // write to a temporary file, then move without overwriting
        Directory.CreateDirectory(outputDirectory);
        var temporary = Path.Combine(outputDirectory, $".{Path.GetFileName(packagePath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                ArchiveWriter.Write(stream, Entries(manifestBytes, licensePath, works));
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (new FileInfo(temporary).Length > limits.MaxPackageBytes)
            {
                Find(LexPackRule.Limit, null, Path.GetFileName(packagePath), $"package larger than {limits.MaxPackageBytes} bytes");
                return Rejected(packagePath);
            }

            // self-check: every written package must install
            using (var archive = LexPackageArchive.Open(temporary, limits))
            {
                foreach (var problem in archive.Verify(cancellationToken))
                {
                    Find(LexPackRule.SnapshotStale, null, null, $"a file changed while packing: {problem}");
                }
            }
            if (findings.Count > 0)
            {
                return Rejected(packagePath);
            }

            try
            {
                File.Move(temporary, packagePath, overwrite: false);
            }
            catch (IOException) when (File.Exists(packagePath))
            {
                Find(LexPackRule.VersionExists, null, Path.GetFileName(packagePath),
                    "the package file exists already; published versions are immutable");
                return Rejected(packagePath);
            }
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }

        using var written = File.OpenRead(packagePath);
        return new LexPackResult
        {
            Findings = findings,
            Notices = notices,
            Snapshots = snapshots,
            Manifest = manifest,
            PackagePath = packagePath,
            PackageSha256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(written)),
            PackageSize = written.Length
        };
    }

    private static SatelliteWork ReadSatellite(string directory, string name, LexEvidenceLevel evidence,
        List<LexOmittedDeclaration> omitted, PackageLimits limits, Action<LexPackRule, string, string, string> find)
    {
        var lexDirectory = Path.Combine(directory, ".lex");
        var work = new SatelliteWork { Name = name };
        if (!Directory.Exists(directory))
        {
            find(LexPackRule.SnapshotMissing, name, name, "satellite folder not found");
            return null;
        }

        // regulation-package.json of the satellite
        ReadRegulationPackage(Path.Combine(directory, RegulationPackageFileName), out var regulationProblem, out var regulationName);
        if (regulationProblem != null)
        {
            find(LexPackRule.Regulation, name, RegulationPackageFileName, regulationProblem);
        }
        work.RegulationName = regulationName;

        // links are no source: a packed file must be the file of the .lex folder
        if (IsLink(new DirectoryInfo(lexDirectory)))
        {
            find(LexPackRule.Path, name, ".lex", "the .lex folder is a link");
            return work;
        }
        foreach (var fileName in new[] { LexManifestFileName, SnapshotOperation.SnapshotFileName })
        {
            if (IsLink(new FileInfo(Path.Combine(lexDirectory, fileName))))
            {
                find(LexPackRule.Path, name, fileName, "the file is a link");
                return work;
            }
        }

        // lex.json and snapshot.json
        Manifest lexManifest;
        try
        {
            lexManifest = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(Path.Combine(lexDirectory, LexManifestFileName)),
                LexJson.ManifestOptions) ?? throw new JsonException("lex.json is empty");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            find(LexPackRule.SnapshotMissing, name, LexManifestFileName, $"lex.json is missing or not readable: {exception.Message}");
            return work;
        }
        var snapshotPath = Path.Combine(lexDirectory, SnapshotOperation.SnapshotFileName);
        try
        {
            work.SnapshotBytes = File.ReadAllBytes(snapshotPath);
            work.Snapshot = LexPackageRules.ParseSnapshot(work.SnapshotBytes, LexNames.SnapshotFileName);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or PackageFormatException)
        {
            find(LexPackRule.SnapshotMissing, name, LexNames.SnapshotFileName, $"snapshot.json is missing or not readable: {exception.Message}");
            work.SnapshotBytes = null;
            return work;
        }
        var snapshot = work.Snapshot;
        if (!DateTime.TryParse(snapshot.Created, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var created))
        {
            find(LexPackRule.SnapshotMissing, name, LexNames.SnapshotFileName, "snapshot.json has no valid creation time");
        }
        work.Created = created;

        // the files of the snapshot
        var contentNames = LexPackageRules.ContentNames(snapshot);
        var files = new Dictionary<string, SnapshotFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in snapshot.Files ?? [])
        {
            var fileName = LexPackageRules.FileName(file);
            if (string.IsNullOrWhiteSpace(fileName))
            {
                continue;
            }
            if (files.TryGetValue(fileName, out var existing))
            {
                if (!PackageJson.SameHash(existing.Sha256, file.Sha256))
                {
                    find(LexPackRule.FileConflict, name, fileName, "the file is listed with different hashes");
                }
                continue;
            }
            files[fileName] = file;
            var pathProblem = PackagePath.SegmentProblem(fileName, limits.MaxSegmentLength) ??
                              PackagePath.Problem(LexNames.FilePath(name, fileName), limits.MaxPathLength, limits.MaxSegmentLength);
            if (pathProblem != null)
            {
                find(LexPackRule.Path, name, fileName, pathProblem);
            }
        }
        foreach (var path in new[] { LexNames.SnapshotPath(name), LexNames.IndexPath(name) })
        {
            var pathProblem = PackagePath.Problem(path, limits.MaxPathLength, limits.MaxSegmentLength);
            if (pathProblem != null)
            {
                find(LexPackRule.Path, name, path, pathProblem);
            }
        }

        var omittedNames = new Dictionary<string, LexOmittedDeclaration>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in omitted)
        {
            if (!files.TryGetValue(entry.FileName, out var file))
            {
                find(LexPackRule.OmittedInvalid, name, entry.FileName, "the file is not listed in the snapshot");
            }
            else if (contentNames.Contains(entry.FileName))
            {
                find(LexPackRule.OmittedInvalid, name, entry.FileName, "a content file cannot be omitted");
            }
            else if (omittedNames.TryAdd(entry.FileName, entry))
            {
                work.Omitted.Add(new LexOmittedFile { FileName = LexPackageRules.FileName(file), Sha256 = file.Sha256?.ToLowerInvariant(), Reason = entry.Reason });
            }
        }

        var absent = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (fileName, file) in files)
        {
            var localPath = Path.Combine(lexDirectory, fileName);
            var isContent = contentNames.Contains(fileName);
            if (IsLink(new FileInfo(localPath)))
            {
                // not read: the verification below takes the hash from the snapshot
                absent.Add(fileName);
                find(LexPackRule.Path, name, fileName, "the file is a link");
                continue;
            }
            if (!File.Exists(localPath))
            {
                absent.Add(fileName);
                if (isContent)
                {
                    find(LexPackRule.FileMissing, name, fileName, "content file missing in the .lex folder");
                }
                else if (evidence == LexEvidenceLevel.Evidence && !omittedNames.ContainsKey(fileName))
                {
                    find(LexPackRule.FileMissing, name, fileName, "evidence document missing in the .lex folder and not listed as omitted");
                }
                continue;
            }
            if (!isContent && (evidence == LexEvidenceLevel.Snapshot || omittedNames.ContainsKey(fileName)))
            {
                continue;
            }
            var size = new FileInfo(localPath).Length;
            if (size > limits.MaxEntryBytes)
            {
                find(LexPackRule.Limit, name, fileName, $"file larger than {limits.MaxEntryBytes} bytes");
            }
            work.Files.Add((LexPackageRules.FileName(file), localPath, ContentHash.FileHash(localPath), size,
                isContent ? LexFileKind.Content : LexFileKind.Evidence));
        }

        // the snapshot must match lex.json and the .lex folder, like LexVerify
        foreach (var difference in Verifier.Verify(lexManifest, snapshot, lexDirectory, absent))
        {
            find(LexPackRule.SnapshotStale, name, null, difference);
        }
        foreach (var entry in (snapshot.Values ?? []).Where(x => x.Open))
        {
            find(LexPackRule.OpenEntry, name, entry.Key, "the entry is open and needs a new verification");
        }
        using (var document = JsonDocument.Parse(PackageJson.WithoutBom(work.SnapshotBytes)))
        {
            foreach (var (path, finding) in CredentialScanner.ScanJson(document.RootElement))
            {
                find(LexPackRule.Credential, name, path, finding);
            }
        }

        // lookup index of the Regulation folder
        try
        {
            work.IndexBytes = LexRegulationIndex.Build(directory).ToBytes();
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            find(LexPackRule.Regulation, name, "Regulation", $"the regulation files cannot be read: {exception.Message}");
        }
        return work;
    }

    private static LexPackageManifest BuildManifest(LexPackageDeclaration declaration, LexEvidenceLevel evidence,
        LexPackageRegulation regulation, List<SatelliteWork> works, PackageFileEntry license, string tool)
    {
        var satellites = works.Select(work => new LexPackageSatellite
        {
            Name = work.Name,
            Authority = work.Snapshot.Authority,
            Regulation = work.Snapshot.Regulation,
            ValidFrom = work.Snapshot.ValidFrom,
            RegulationName = work.RegulationName,
            SourceHash = work.Snapshot.SourceHash?.ToLowerInvariant(),
            Snapshot = Entry(LexNames.SnapshotPath(work.Name), work.SnapshotBytes),
            Index = Entry(LexNames.IndexPath(work.Name), work.IndexBytes),
            Files = work.Files
                .Select(x => new LexPackageFile { Path = LexNames.FilePath(work.Name, x.Name), Sha256 = x.Sha256, Size = x.Size, Kind = x.Kind })
                .OrderBy(x => x.Path, StringComparer.Ordinal)
                .ToList(),
            OmittedFiles = work.Omitted
        }).ToList();

        var draft = new LexPackageManifest
        {
            Schema = PackageJson.SchemaVersion,
            PackageId = declaration.PackageId,
            Version = declaration.Version,
            Created = PackageJson.Timestamp(works.Max(x => x.Created)),
            Tool = tool,
            Regulation = regulation,
            Evidence = evidence,
            Satellites = satellites,
            PackageFiles = license == null ? [] : [license]
        };
        return new LexPackageManifest
        {
            Schema = draft.Schema,
            PackageId = draft.PackageId,
            Version = draft.Version,
            Created = draft.Created,
            Tool = draft.Tool,
            Regulation = draft.Regulation,
            Evidence = draft.Evidence,
            Satellites = draft.Satellites,
            PackageFiles = draft.PackageFiles,
            ContentHash = draft.ComputeContentHash()
        };
    }

    private static PackageFileEntry Entry(string path, byte[] bytes) => new()
    {
        Path = path,
        Sha256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)),
        Size = bytes.LongLength
    };

    private static IEnumerable<(string Name, Func<Stream> Open)> Entries(byte[] manifestBytes, string licensePath,
        List<SatelliteWork> works)
    {
        yield return (LexNames.ManifestFileName, () => new MemoryStream(manifestBytes, writable: false));
        if (licensePath != null)
        {
            yield return (LexNames.LicenseFileName, () => File.OpenRead(licensePath));
        }
        foreach (var work in works)
        {
            var snapshotBytes = work.SnapshotBytes;
            var indexBytes = work.IndexBytes;
            yield return (LexNames.SnapshotPath(work.Name), () => new MemoryStream(snapshotBytes, writable: false));
            yield return (LexNames.IndexPath(work.Name), () => new MemoryStream(indexBytes, writable: false));
            foreach (var file in work.Files)
            {
                var localPath = file.LocalPath;
                yield return (LexNames.FilePath(work.Name, file.Name), () => File.OpenRead(localPath));
            }
        }
    }

    /// <summary>An existing file or folder that is a link, or a dangling link</summary>
    private static bool IsLink(FileSystemInfo info) =>
        info.LinkTarget != null || (info.Exists && FileSystemLinks.IsLink(info));

    /// <summary>Resolve a declaration path (forward slashes) against a folder</summary>
    private static string Resolve(string baseDirectory, string relativePath) =>
        Path.GetFullPath(Path.Combine(baseDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar)));

    private static LexPackageRegulation ReadRegulationPackage(string path, out string problem)
    {
        var packageId = ReadRegulationPackage(path, out problem, out var name);
        return new LexPackageRegulation { PackageId = packageId, Name = name };
    }

    /// <summary>packageId and regulationName of a regulation-package.json</summary>
    private static string ReadRegulationPackage(string path, out string problem, out string regulationName)
    {
        regulationName = null;
        try
        {
            using var document = JsonDocument.Parse(PackageJson.WithoutBom(File.ReadAllBytes(path)), LexJson.DocumentOptions);
            var root = document.RootElement;
            string Text(string property) =>
                root.ValueKind == JsonValueKind.Object && root.TryGetProperty(property, out var value) &&
                value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
                    ? value.GetString()
                    : null;
            var packageId = Text("packageId");
            regulationName = Text("regulationName");
            problem = packageId == null || regulationName == null
                ? $"{Path.GetFileName(path)} has no packageId or regulationName"
                : null;
            return packageId;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            problem = $"{Path.GetFileName(path)} is missing or not readable";
            return null;
        }
    }
}
