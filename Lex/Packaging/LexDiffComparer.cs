using System;
using System.Collections.Generic;
using System.Linq;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Comparison of one satellite between two versions: entries, sources and lookup index. A missing side
/// (added or removed satellite) is an empty snapshot and index.
/// </summary>
internal static class LexDiffComparer
{
    /// <summary>The compared entry fields in the order they are reported</summary>
    private static readonly string[] FieldNames =
    [
        "content", "contentFile", "contentMap", "unit", "sourceUrls", "sourceLocation", "sourceQuote",
        "referenceYear", "legalReference", "documentRef", "verification", "open"
    ];

    internal static LexSatelliteDiff Compare(string name,
        string sourceHashA, Snapshot snapshotA, LexRegulationIndex indexA,
        string sourceHashB, Snapshot snapshotB, LexRegulationIndex indexB)
    {
        var entries = CompareEntries(snapshotA, snapshotB);
        var sources = CompareSources(snapshotA, snapshotB);
        var index = CompareIndex(indexA, indexB);
        var kind = snapshotA == null ? LexDiffKind.Added
            : snapshotB == null ? LexDiffKind.Removed
            : !PackageJson.SameHash(sourceHashA, sourceHashB) || entries.Count > 0 || sources.Count > 0 || index.Count > 0
                ? LexDiffKind.Changed
                : LexDiffKind.Unchanged;
        return new LexSatelliteDiff
        {
            Name = name,
            Kind = kind,
            SourceHashA = sourceHashA,
            SourceHashB = sourceHashB,
            Entries = entries,
            Sources = sources,
            Index = index
        };
    }

    private static List<LexEntryDiff> CompareEntries(Snapshot snapshotA, Snapshot snapshotB)
    {
        var a = Entries(snapshotA);
        var b = Entries(snapshotB);
        var hashesA = FileHashes(snapshotA);
        var hashesB = FileHashes(snapshotB);
        var result = new List<LexEntryDiff>();
        foreach (var key in a.Keys.Concat(b.Keys).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal))
        {
            a.TryGetValue(key, out var entryA);
            b.TryGetValue(key, out var entryB);
            if (entryA != null && entryB == null)
            {
                result.Add(new LexEntryDiff { Key = key, Kind = LexDiffKind.Removed, ContentA = entryA.Content });
            }
            else if (entryA == null && entryB != null)
            {
                result.Add(new LexEntryDiff { Key = key, Kind = LexDiffKind.Added, ContentB = entryB.Content });
            }
            else if (entryA != null)
            {
                var fields = ChangedFields(entryA, hashesA, entryB, hashesB);
                if (fields.Count > 0)
                {
                    result.Add(new LexEntryDiff
                    {
                        Key = key, Kind = LexDiffKind.Changed, Fields = fields,
                        ContentA = entryA.Content, ContentB = entryB.Content
                    });
                }
            }
        }
        return result;
    }

    private static List<string> ChangedFields(Entry a, Dictionary<string, string> hashesA, Entry b,
        Dictionary<string, string> hashesB)
    {
        var changed = new List<string>();
        foreach (var field in FieldNames)
        {
            var same = field switch
            {
                "content" => Same(a.Content, b.Content),
                "contentFile" => Same(FileId(a.ContentFile, hashesA), FileId(b.ContentFile, hashesB)),
                "contentMap" => Same(FileId(a.ContentMap, hashesA), FileId(b.ContentMap, hashesB)),
                "unit" => Same(a.Unit, b.Unit),
                "sourceUrls" => a.Urls.SequenceEqual(b.Urls, StringComparer.Ordinal),
                "sourceLocation" => Same(a.SourceLocation, b.SourceLocation),
                "sourceQuote" => Same(a.SourceQuote, b.SourceQuote),
                "referenceYear" => a.ReferenceYear == b.ReferenceYear,
                "legalReference" => Same(a.LegalReference, b.LegalReference),
                "documentRef" => Same(a.DocumentRef, b.DocumentRef),
                "verification" => Same(a.Verification?.HashInput(), b.Verification?.HashInput()),
                _ => a.Open == b.Open
            };
            if (!same)
            {
                changed.Add(field);
            }
        }
        return changed;
    }

    private static bool Same(string a, string b) =>
        string.Equals(a, b, StringComparison.Ordinal);

    /// <summary>
    /// Identity of a content file or map: the hash recorded in the snapshot (with the entry name of an archive
    /// reference), so a renamed file with the same content is not a difference
    /// </summary>
    private static string FileId(string reference, Dictionary<string, string> hashes)
    {
        if (string.IsNullOrWhiteSpace(reference))
        {
            return null;
        }
        var (path, entry) = ContentSource.Split(reference);
        var hash = hashes.GetValueOrDefault(path)?.ToLowerInvariant() ?? "name:" + path;
        return entry == null ? hash : hash + "!" + entry;
    }

    private static Dictionary<string, string> FileHashes(Snapshot snapshot)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in snapshot?.Files ?? [])
        {
            var name = LexPackageRules.FileName(file);
            if (!string.IsNullOrWhiteSpace(name) && file.Sha256 != null)
            {
                result.TryAdd(name, file.Sha256);
            }
        }
        return result;
    }

    private static Dictionary<string, Entry> Entries(Snapshot snapshot)
    {
        var result = new Dictionary<string, Entry>(StringComparer.Ordinal);
        foreach (var entry in snapshot?.Values ?? [])
        {
            if (entry.Key != null)
            {
                result.TryAdd(entry.Key, entry);
            }
        }
        return result;
    }

    private static List<LexSourceDiff> CompareSources(Snapshot snapshotA, Snapshot snapshotB)
    {
        var a = Sources(snapshotA);
        var b = Sources(snapshotB);
        var result = new List<LexSourceDiff>();
        foreach (var url in a.Keys.Concat(b.Keys).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal))
        {
            a.TryGetValue(url, out var sourceA);
            b.TryGetValue(url, out var sourceB);
            if (sourceA != null && sourceB == null)
            {
                result.Add(new LexSourceDiff { Url = url, Kind = LexDiffKind.Removed });
            }
            else if (sourceA == null && sourceB != null)
            {
                result.Add(new LexSourceDiff { Url = url, Kind = LexDiffKind.Added });
            }
            else if (sourceA != null && sourceB != null &&
                     (!Same(sourceA.Description, sourceB.Description) || !Same(sourceA.LegalBasis, sourceB.LegalBasis) ||
                      sourceA.IsFourEyes != sourceB.IsFourEyes || sourceA.IsOfficial != sourceB.IsOfficial))
            {
                result.Add(new LexSourceDiff { Url = url, Kind = LexDiffKind.Changed });
            }
        }
        return result;
    }

    private static Dictionary<string, Source> Sources(Snapshot snapshot)
    {
        var result = new Dictionary<string, Source>(StringComparer.Ordinal);
        foreach (var source in snapshot?.Sources ?? [])
        {
            if (!string.IsNullOrWhiteSpace(source.Url))
            {
                result.TryAdd(source.Url, source);
            }
        }
        return result;
    }

    private static List<LexIndexDiff> CompareIndex(LexRegulationIndex indexA, LexRegulationIndex indexB)
    {
        var a = Lookups(indexA);
        var b = Lookups(indexB);
        var result = new List<LexIndexDiff>();
        foreach (var lookup in a.Keys.Concat(b.Keys).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal))
        {
            var hasA = a.TryGetValue(lookup, out var keysA);
            var hasB = b.TryGetValue(lookup, out var keysB);
            keysA ??= [];
            keysB ??= [];
            if (hasA != hasB)
            {
                result.Add(new LexIndexDiff { Lookup = lookup, Key = null, Kind = hasB ? LexDiffKind.Added : LexDiffKind.Removed });
            }
            foreach (var key in keysA.Concat(keysB).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal))
            {
                var inA = keysA.Contains(key);
                var inB = keysB.Contains(key);
                if (inA != inB)
                {
                    result.Add(new LexIndexDiff { Lookup = lookup, Key = key, Kind = inB ? LexDiffKind.Added : LexDiffKind.Removed });
                }
            }
        }
        return result;
    }

    /// <summary>The value keys of each lookup name across the regulations of an index</summary>
    private static Dictionary<string, HashSet<string>> Lookups(LexRegulationIndex index)
    {
        var result = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var lookup in (index?.Regulations ?? []).SelectMany(x => x.Lookups))
        {
            if (!result.TryGetValue(lookup.Name, out var keys))
            {
                keys = new HashSet<string>(StringComparer.Ordinal);
                result[lookup.Name] = keys;
            }
            keys.UnionWith(lookup.Keys);
        }
        return result;
    }
}
