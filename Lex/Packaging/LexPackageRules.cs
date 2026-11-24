using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Rules shared by packing, reading and installing lex packages: classification of the snapshot files and
/// the check of the manifest against the snapshots of its satellites
/// </summary>
internal static class LexPackageRules
{
    /// <summary>
    /// File names of the snapshot that are content files: named by an entry as content file (the part before
    /// <c>!</c> for archive entries) or as content map
    /// </summary>
    internal static HashSet<string> ContentNames(Snapshot snapshot)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in snapshot.Values ?? [])
        {
            if (!string.IsNullOrWhiteSpace(value.ContentFile))
            {
                names.Add(ContentSource.Split(value.ContentFile).Path);
            }
            if (!string.IsNullOrWhiteSpace(value.ContentMap))
            {
                names.Add(value.ContentMap);
            }
        }
        return names;
    }

    /// <summary>Local file name of a snapshot file</summary>
    internal static string FileName(SnapshotFile file) =>
        file.ContentFile ?? file.FileName;

    /// <summary>
    /// Parse snapshot bytes
    /// </summary>
    /// <exception cref="PackageFormatException">No valid snapshot</exception>
    internal static Snapshot ParseSnapshot(byte[] bytes, string path)
    {
        try
        {
            var offset = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
            return JsonSerializer.Deserialize<Snapshot>(bytes.AsSpan(offset), LexJson.SnapshotOptions) ??
                   throw new PackageFormatException($"'{path}' is empty.", path);
        }
        catch (JsonException exception)
        {
            throw new PackageFormatException($"'{path}' is no valid snapshot: {exception.Message}", path);
        }
    }

    /// <summary>
    /// Check a manifest against its satellite snapshots: header values, every packed file listed in the snapshot
    /// with the same hash and class, every content file packed, and with evidence level <c>evidence</c> every
    /// evidence document packed or listed as omitted
    /// </summary>
    /// <param name="manifest">Package manifest</param>
    /// <param name="readSnapshot">Reads the snapshot of a satellite; throws <see cref="PackageFormatException"/></param>
    /// <param name="problems">Collected problems</param>
    internal static void CheckSnapshots(LexPackageManifest manifest, Func<LexPackageSatellite, Snapshot> readSnapshot,
        List<string> problems)
    {
        foreach (var satellite in manifest.Satellites)
        {
            Snapshot snapshot;
            try
            {
                snapshot = readSnapshot(satellite);
            }
            catch (PackageFormatException exception)
            {
                problems.Add(exception.Message);
                continue;
            }
            var prefix = $"Satellite '{satellite.Name}'";
            Compare(problems, prefix, "authority", satellite.Authority, snapshot.Authority);
            Compare(problems, prefix, "regulation", satellite.Regulation, snapshot.Regulation);
            Compare(problems, prefix, "validFrom", satellite.ValidFrom, snapshot.ValidFrom);
            if (!PackageJson.SameHash(satellite.SourceHash, snapshot.SourceHash))
            {
                problems.Add($"{prefix}: sourceHash differs from the snapshot");
            }

            var snapshotFiles = new Dictionary<string, SnapshotFile>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in snapshot.Files ?? [])
            {
                var name = FileName(file);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    snapshotFiles.TryAdd(name, file);
                }
            }
            var contentNames = ContentNames(snapshot);
            var filesPrefix = LexNames.FilePath(satellite.Name, string.Empty);
            var packed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in satellite.Files)
            {
                var name = file.Path.StartsWith(filesPrefix, StringComparison.Ordinal) ? file.Path[filesPrefix.Length..] : file.Path;
                packed.Add(name);
                if (!snapshotFiles.TryGetValue(name, out var snapshotFile))
                {
                    problems.Add($"{prefix}: file '{name}' is not listed in the snapshot");
                    continue;
                }
                if (!PackageJson.SameHash(file.Sha256, snapshotFile.Sha256) ||
                    snapshotFile.FileSizeBytes != 0 && snapshotFile.FileSizeBytes != file.Size)
                {
                    problems.Add($"{prefix}: file '{name}' differs from the snapshot");
                }
                var kind = contentNames.Contains(name) ? LexFileKind.Content : LexFileKind.Evidence;
                if (kind != file.Kind)
                {
                    problems.Add($"{prefix}: file '{name}' is listed as {LexNames.ToJson(file.Kind)}, the snapshot makes it {LexNames.ToJson(kind)}");
                }
            }
            foreach (var name in contentNames.Where(x => snapshotFiles.ContainsKey(x) && !packed.Contains(x)))
            {
                problems.Add($"{prefix}: content file '{name}' is missing in the package");
            }

            var omitted = satellite.OmittedFiles.Where(x => x.FileName != null)
                .ToDictionary(x => x.FileName, StringComparer.OrdinalIgnoreCase);
            foreach (var entry in omitted.Values)
            {
                if (!snapshotFiles.TryGetValue(entry.FileName, out var snapshotFile) || contentNames.Contains(entry.FileName))
                {
                    problems.Add($"{prefix}: omitted file '{entry.FileName}' is no evidence document of the snapshot");
                }
                else if (!PackageJson.SameHash(entry.Sha256, snapshotFile.Sha256))
                {
                    problems.Add($"{prefix}: omitted file '{entry.FileName}' differs from the snapshot");
                }
                else if (packed.Contains(entry.FileName))
                {
                    problems.Add($"{prefix}: omitted file '{entry.FileName}' is packed");
                }
            }
            if (manifest.Evidence == LexEvidenceLevel.Evidence)
            {
                foreach (var name in snapshotFiles.Keys.Where(x => !contentNames.Contains(x) && !packed.Contains(x) && !omitted.ContainsKey(x)))
                {
                    problems.Add($"{prefix}: evidence document '{name}' is neither packed nor listed as omitted");
                }
            }
        }
    }

    private static void Compare(List<string> problems, string prefix, string field, string manifestValue, string snapshotValue)
    {
        if (!string.Equals(manifestValue, snapshotValue, StringComparison.Ordinal))
        {
            problems.Add($"{prefix}: {field} differs from the snapshot");
        }
    }
}
