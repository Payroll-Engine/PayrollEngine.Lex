using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Manifest <c>lex-package.json</c> in a lex package archive and in an installed version
/// </summary>
public sealed class LexPackageManifest
{
    /// <summary>Format version, 1</summary>
    public int Schema { get; init; }

    /// <summary>Package identifier</summary>
    public string PackageId { get; init; }

    /// <summary>Package version</summary>
    public string Version { get; init; }

    /// <summary>State of the data: the latest creation time of the included snapshots (ISO 8601 UTC,
    /// <c>yyyy-MM-ddTHH:mm:ssZ</c>); not the pack time, so the same state gives the same bytes</summary>
    public string Created { get; init; }

    /// <summary>Packing tool and version, e.g. <c>pecmd LexPack 1.3.1</c></summary>
    public string Tool { get; init; }

    /// <summary>Base regulation</summary>
    public LexPackageRegulation Regulation { get; init; }

    /// <summary>Evidence level</summary>
    public LexEvidenceLevel Evidence { get; init; }

    /// <summary>Satellites in the order of the declaration</summary>
    public List<LexPackageSatellite> Satellites { get; init; } = [];

    /// <summary>Files outside the satellites (license); not part of the content hash</summary>
    public List<PackageFileEntry> PackageFiles { get; init; } = [];

    /// <summary>Content hash (<see cref="ComputeContentHash"/>)</summary>
    public string ContentHash { get; init; }

    /// <summary>
    /// Compute the content hash from the manifest: <c>sha256:</c> and the lower-case hex SHA-256 of the UTF-8 text
    /// that lists, for each satellite sorted by name (ordinal), the lines <c>satellite:</c>, <c>sourceHash:</c>,
    /// <c>snapshot:</c>, <c>index:</c> and one line <c>content:&lt;path&gt;:&lt;sha256&gt;</c> per content file
    /// sorted by path (ordinal), each line ending with a line feed. Package identifier, version, creation time,
    /// tool, evidence level, evidence documents, omitted files and package files are not part of the hash:
    /// two packages with the same lex state have the same content hash.
    /// </summary>
    public string ComputeContentHash()
    {
        var text = new StringBuilder();
        foreach (var satellite in (Satellites ?? []).OrderBy(x => x.Name, StringComparer.Ordinal))
        {
            text.Append("satellite:").Append(satellite.Name).Append('\n');
            text.Append("sourceHash:").Append(satellite.SourceHash?.ToLowerInvariant()).Append('\n');
            text.Append("snapshot:").Append(satellite.Snapshot?.Sha256?.ToLowerInvariant()).Append('\n');
            text.Append("index:").Append(satellite.Index?.Sha256?.ToLowerInvariant()).Append('\n');
            foreach (var file in (satellite.Files ?? []).Where(x => x.Kind == LexFileKind.Content)
                     .OrderBy(x => x.Path, StringComparer.Ordinal))
            {
                text.Append("content:").Append(file.Path).Append(':').Append(file.Sha256?.ToLowerInvariant()).Append('\n');
            }
        }
        return PackageJson.HashText(text.ToString());
    }

    /// <summary>
    /// Parse a manifest. Unknown properties are ignored; a newer format version is rejected, as are two satellites
    /// with the same authority, regulation and validFrom (ignoring case).
    /// </summary>
    /// <param name="json">Manifest bytes</param>
    /// <exception cref="PackageFormatException">The manifest is invalid</exception>
    public static LexPackageManifest Parse(ReadOnlySpan<byte> json) =>
        Parse(json, PackageLimits.Lex);

    /// <summary>
    /// Parse a manifest with the path limits of a package
    /// </summary>
    internal static LexPackageManifest Parse(ReadOnlySpan<byte> json, PackageLimits limits)
    {
        const string fileName = LexNames.ManifestFileName;
        using var document = PackageJson.Parse(json, fileName);
        var root = document.RootElement;
        var schema = PackageJson.Schema(root, fileName);
        var problems = new List<string>();

        var packageId = PackageJson.RequiredString(root, "packageId", null, problems);
        if (packageId != null && (!Packaging.PackageId.IsValid(packageId) || PackagePath.SegmentProblem(packageId) != null))
        {
            problems.Add($"packageId '{packageId}' is invalid");
        }
        var version = PackageJson.RequiredString(root, "version", null, problems);
        if (version != null && (!PackageVersion.TryParse(version, out _) || PackagePath.SegmentProblem(version) != null))
        {
            problems.Add($"version '{version}' is invalid");
        }
        var created = PackageJson.RequiredString(root, "created", null, problems);
        if (created != null && !DateTime.TryParseExact(created, "yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out _))
        {
            problems.Add($"created '{created}': yyyy-MM-ddTHH:mm:ssZ expected");
        }
        var tool = PackageJson.RequiredString(root, "tool", null, problems);

        LexPackageRegulation regulation = null;
        var regulationElement = PackageJson.Object(root, "regulation", null, problems, required: true);
        if (regulationElement != null)
        {
            regulation = new LexPackageRegulation
            {
                PackageId = PackageJson.RequiredString(regulationElement.Value, "packageId", "regulation", problems),
                Name = PackageJson.RequiredString(regulationElement.Value, "name", "regulation", problems)
            };
        }

        var evidence = LexEvidenceLevel.Snapshot;
        var evidenceText = PackageJson.RequiredString(root, "evidence", null, problems);
        if (evidenceText != null)
        {
            var level = LexNames.EvidenceLevel(evidenceText);
            if (level == null)
            {
                problems.Add($"evidence '{evidenceText}': snapshot or evidence expected");
            }
            evidence = level ?? LexEvidenceLevel.Snapshot;
        }

        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { fileName };
        void AddPath(string path, string location)
        {
            if (path == null)
            {
                return;
            }
            if (LexNames.IsReserved(path) || !paths.Add(path))
            {
                problems.Add($"{location}: path '{path}' is reserved or listed more than once");
            }
        }

        var satellites = new List<LexPackageSatellite>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var satelliteItems = PackageJson.Array(root, "satellites", null, problems, required: true).ToList();
        if (satelliteItems.Count == 0 && root.TryGetProperty("satellites", out var satellitesElement) &&
            satellitesElement.ValueKind == JsonValueKind.Array)
        {
            problems.Add("satellites: at least one satellite expected");
        }
        foreach (var (item, path) in satelliteItems)
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                problems.Add($"{path}: object expected");
                continue;
            }
            var satellite = ReadSatellite(item, path, evidence, limits, problems);
            if (satellite.Name != null && !names.Add(satellite.Name))
            {
                problems.Add($"{path}.name: satellite '{satellite.Name}' is listed more than once");
            }
            AddPath(satellite.Snapshot?.Path, $"{path}.snapshot");
            AddPath(satellite.Index?.Path, $"{path}.index");
            foreach (var file in satellite.Files)
            {
                AddPath(file.Path, $"{path}.files");
            }
            satellites.Add(satellite);
        }
        foreach (var group in satellites
                     .Where(x => x.Authority != null && x.Regulation != null && x.ValidFrom != null)
                     .GroupBy(x => $"{x.Authority}/{x.Regulation}/{x.ValidFrom}", StringComparer.OrdinalIgnoreCase)
                     .Where(x => x.Count() > 1))
        {
            problems.Add($"satellites: {string.Join(", ", group.Select(x => x.Name))} have the same authority, regulation and validFrom ({group.Key})");
        }

        var packageFiles = new List<PackageFileEntry>();
        foreach (var (item, path) in PackageJson.Array(root, "packageFiles", null, problems, required: true))
        {
            var file = PackageJson.ReadFile(item, path, problems, limits);
            if (file.Path != null && file.Path.StartsWith(LexNames.SatellitesFolder + "/", StringComparison.OrdinalIgnoreCase))
            {
                problems.Add($"{path}.path '{file.Path}': package files are outside the satellites folder");
            }
            AddPath(file.Path, path);
            packageFiles.Add(file);
        }

        var contentHash = PackageJson.RequiredString(root, "contentHash", null, problems);
        if (contentHash != null && !PackageJson.IsPrefixedSha256(contentHash))
        {
            problems.Add("contentHash: sha256: and 64 hex characters expected");
        }

        PackageJson.ThrowIfAny(problems, fileName);
        return new LexPackageManifest
        {
            Schema = schema,
            PackageId = packageId,
            Version = version,
            Created = created,
            Tool = tool,
            Regulation = regulation,
            Evidence = evidence,
            Satellites = satellites,
            PackageFiles = packageFiles,
            ContentHash = contentHash?.ToLowerInvariant()
        };
    }

    private static LexPackageSatellite ReadSatellite(JsonElement item, string path, LexEvidenceLevel evidence,
        PackageLimits limits, List<string> problems)
    {
        var name = PackageJson.RequiredString(item, "name", path, problems);
        if (name != null && PackagePath.SegmentProblem(name, limits.MaxSegmentLength) is { } nameProblem)
        {
            problems.Add($"{path}.name '{name}': {nameProblem}");
            name = null;
        }
        var validFrom = PackageJson.RequiredString(item, "validFrom", path, problems);
        if (validFrom != null && !DateTime.TryParseExact(validFrom, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        {
            problems.Add($"{path}.validFrom '{validFrom}': yyyy-MM-dd expected");
        }
        var sourceHash = PackageJson.RequiredString(item, "sourceHash", path, problems);
        if (sourceHash != null && !PackageJson.IsPrefixedSha256(sourceHash))
        {
            problems.Add($"{path}.sourceHash: sha256: and 64 hex characters expected");
        }

        PackageFileEntry ReadFixed(string property, string expected)
        {
            var element = PackageJson.Object(item, property, path, problems, required: true);
            if (element == null)
            {
                return null;
            }
            var file = PackageJson.ReadFile(element.Value, $"{path}.{property}", problems, limits);
            if (name != null && file.Path != null && !string.Equals(file.Path, expected, StringComparison.Ordinal))
            {
                problems.Add($"{path}.{property}.path: '{expected}' expected");
            }
            return file;
        }

        var snapshot = ReadFixed("snapshot", name == null ? null : LexNames.SnapshotPath(name));
        var index = ReadFixed("index", name == null ? null : LexNames.IndexPath(name));

        var files = new List<LexPackageFile>();
        var filesPrefix = name == null ? null : LexNames.FilePath(name, string.Empty);
        foreach (var (fileItem, filePath) in PackageJson.Array(item, "files", path, problems, required: true))
        {
            var file = PackageJson.ReadFile(fileItem, filePath, problems, limits);
            if (filesPrefix != null && file.Path != null &&
                (!file.Path.StartsWith(filesPrefix, StringComparison.Ordinal) || file.Path[filesPrefix.Length..].Contains('/')))
            {
                problems.Add($"{filePath}.path '{file.Path}': a file directly below '{filesPrefix}' expected");
            }
            var kindText = fileItem.ValueKind == JsonValueKind.Object
                ? PackageJson.RequiredString(fileItem, "kind", filePath, problems)
                : null;
            var kind = kindText == null ? null : LexNames.FileKind(kindText);
            if (kindText != null && kind == null)
            {
                problems.Add($"{filePath}.kind '{kindText}': content or evidence expected");
            }
            if (kind == LexFileKind.Evidence && evidence == LexEvidenceLevel.Snapshot)
            {
                problems.Add($"{filePath}: evidence document in a package with evidence level snapshot");
            }
            files.Add(new LexPackageFile { Path = file.Path, Sha256 = file.Sha256, Size = file.Size, Kind = kind ?? LexFileKind.Content });
        }

        var omitted = new List<LexOmittedFile>();
        foreach (var (omittedItem, omittedPath) in PackageJson.Array(item, "omittedFiles", path, problems, required: true))
        {
            if (omittedItem.ValueKind != JsonValueKind.Object)
            {
                problems.Add($"{omittedPath}: object expected");
                continue;
            }
            var sha = PackageJson.RequiredString(omittedItem, "sha256", omittedPath, problems);
            if (sha != null && !PackageJson.IsSha256(sha))
            {
                problems.Add($"{omittedPath}.sha256: 64 hex characters expected");
            }
            omitted.Add(new LexOmittedFile
            {
                FileName = PackageJson.RequiredString(omittedItem, "fileName", omittedPath, problems),
                Sha256 = sha?.ToLowerInvariant(),
                Reason = PackageJson.RequiredString(omittedItem, "reason", omittedPath, problems)
            });
        }
        if (omitted.Count > 0 && evidence == LexEvidenceLevel.Snapshot)
        {
            problems.Add($"{path}.omittedFiles: only with evidence level evidence");
        }

        return new LexPackageSatellite
        {
            Name = name,
            Authority = PackageJson.RequiredString(item, "authority", path, problems),
            Regulation = PackageJson.RequiredString(item, "regulation", path, problems),
            ValidFrom = validFrom,
            RegulationName = PackageJson.RequiredString(item, "regulationName", path, problems),
            SourceHash = sourceHash?.ToLowerInvariant(),
            Snapshot = snapshot,
            Index = index,
            Files = files,
            OmittedFiles = omitted
        };
    }

    /// <summary>
    /// Deterministic manifest bytes: UTF-8 without BOM, LF, two spaces, properties in the order of the format,
    /// satellites in the given order, files sorted by path (ordinal)
    /// </summary>
    public byte[] ToBytes() =>
        PackageJson.Write(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("schema", Schema);
            writer.WriteString("packageId", PackageId);
            writer.WriteString("version", Version);
            writer.WriteString("created", Created);
            writer.WriteString("tool", Tool);
            writer.WriteStartObject("regulation");
            writer.WriteString("packageId", Regulation?.PackageId);
            writer.WriteString("name", Regulation?.Name);
            writer.WriteEndObject();
            writer.WriteString("evidence", LexNames.ToJson(Evidence));
            writer.WriteStartArray("satellites");
            foreach (var satellite in Satellites ?? [])
            {
                writer.WriteStartObject();
                writer.WriteString("name", satellite.Name);
                writer.WriteString("authority", satellite.Authority);
                writer.WriteString("regulation", satellite.Regulation);
                writer.WriteString("validFrom", satellite.ValidFrom);
                writer.WriteString("regulationName", satellite.RegulationName);
                writer.WriteString("sourceHash", satellite.SourceHash?.ToLowerInvariant());
                writer.WritePropertyName("snapshot");
                PackageJson.WriteFile(writer, satellite.Snapshot);
                writer.WritePropertyName("index");
                PackageJson.WriteFile(writer, satellite.Index);
                writer.WriteStartArray("files");
                foreach (var file in (satellite.Files ?? []).OrderBy(x => x.Path, StringComparer.Ordinal))
                {
                    writer.WriteStartObject();
                    writer.WriteString("path", file.Path);
                    writer.WriteString("sha256", file.Sha256?.ToLowerInvariant());
                    writer.WriteNumber("size", file.Size);
                    writer.WriteString("kind", LexNames.ToJson(file.Kind));
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                writer.WriteStartArray("omittedFiles");
                foreach (var omitted in satellite.OmittedFiles ?? [])
                {
                    writer.WriteStartObject();
                    writer.WriteString("fileName", omitted.FileName);
                    writer.WriteString("sha256", omitted.Sha256?.ToLowerInvariant());
                    writer.WriteString("reason", omitted.Reason);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteStartArray("packageFiles");
            foreach (var file in (PackageFiles ?? []).OrderBy(x => x.Path, StringComparer.Ordinal))
            {
                PackageJson.WriteFile(writer, file);
            }
            writer.WriteEndArray();
            writer.WriteString("contentHash", ContentHash?.ToLowerInvariant());
            writer.WriteEndObject();
        });

    /// <summary>All files of the manifest with their kind (null for snapshot, index and package files)</summary>
    internal IEnumerable<(PackageFileEntry File, LexFileKind? Kind, LexPackageSatellite Satellite)> AllFiles()
    {
        foreach (var satellite in Satellites ?? [])
        {
            yield return (satellite.Snapshot, null, satellite);
            yield return (satellite.Index, null, satellite);
            foreach (var file in satellite.Files ?? [])
            {
                yield return (new PackageFileEntry { Path = file.Path, Sha256 = file.Sha256, Size = file.Size }, file.Kind, satellite);
            }
        }
        foreach (var file in PackageFiles ?? [])
        {
            yield return (file, null, null);
        }
    }
}
