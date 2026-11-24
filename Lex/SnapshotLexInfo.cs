using System;
using System.Collections.Generic;
using System.Linq;
using PayrollEngine.Lex.Packaging;

namespace PayrollEngine.Lex;

/// <summary>
/// Maps a snapshot to the answer model of <see cref="ILexSource"/>; the same mapping for every source that reads
/// snapshots. A snapshot is a sealed state: its state is <see cref="LexSnapshotState.Current"/>, every entry is
/// <see cref="LexEntrySnapshotState.Current"/>. A snapshot holds no languages and no exclusions.
/// </summary>
public static class SnapshotLexInfo
{
    /// <summary>
    /// Summary of a snapshot
    /// </summary>
    /// <param name="snapshot">Snapshot</param>
    /// <param name="manifestId">Manifest identifier in the source</param>
    /// <param name="satellite">Satellite name</param>
    /// <param name="contentHash">Content hash reported for the snapshot (e.g. the content hash of its package)</param>
    public static LexManifestInfo ManifestInfo(Snapshot snapshot, string manifestId, string satellite, string contentHash)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var values = snapshot.Values ?? [];
        var contentNames = LexPackageRules.ContentNames(snapshot);
        return new LexManifestInfo
        {
            Id = manifestId,
            Satellite = satellite,
            Authority = snapshot.Authority,
            Regulation = snapshot.Regulation,
            ValidFrom = snapshot.ValidFrom,
            Provider = snapshot.Provider,
            Entries = values.Count,
            OpenEntries = values.Count(x => x.Open),
            AutoVerified = values.Count(x => x.Verification?.Mode == Verification.ModeAuto),
            ManualVerified = values.Count(x => x.Verification?.Mode == Verification.ModeManual),
            WithoutVerification = values.Count(x => x.Verification == null),
            Sources = snapshot.Sources?.Count ?? 0,
            Files = (snapshot.Files ?? []).Count(x => !contentNames.Contains(LexPackageRules.FileName(x) ?? string.Empty)),
            Exclusions = 0,
            SnapshotState = LexSnapshotState.Current,
            ContentHash = contentHash
        };
    }

    /// <summary>
    /// All entries of a snapshot in document order
    /// </summary>
    /// <param name="snapshot">Snapshot</param>
    /// <param name="manifestId">Manifest identifier in the source</param>
    /// <param name="contentHash">Content hash reported for the snapshot</param>
    public static IReadOnlyList<LexEntryInfo> EntryInfos(Snapshot snapshot, string manifestId, string contentHash)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var allSources = snapshot.Sources ?? [];
        return (snapshot.Values ?? []).Select(entry =>
        {
            var urls = entry.Urls.ToHashSet(StringComparer.Ordinal);
            var sources = allSources.Where(x => x.Url != null && urls.Contains(x.Url)).ToList();
            return new LexEntryInfo
            {
                ManifestId = manifestId,
                Entry = entry,
                Sources = sources,
                Review = sources.Any(x => x.IsFourEyes)
                    ? Source.ReviewFourEyes
                    : sources.Select(x => x.Review).FirstOrDefault(x => x != null),
                SnapshotState = LexEntrySnapshotState.Current,
                ContentHash = contentHash
            };
        }).ToList();
    }
}
