using System.Collections.Generic;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Difference of one data satellite between two lex package versions. The lists hold only differences, sorted
/// by key, URL or lookup and key (ordinal). For an added or removed satellite they list everything the satellite holds.
/// </summary>
public sealed class LexSatelliteDiff
{
    /// <summary>Satellite name</summary>
    public string Name { get; init; }

    /// <summary>Unchanged, added, removed, or changed (other source hash, entries, sources or index)</summary>
    public LexDiffKind Kind { get; init; }

    /// <summary>Source hash in the first version, null when the satellite is added</summary>
    public string SourceHashA { get; init; }

    /// <summary>Source hash in the second version, null when the satellite is removed</summary>
    public string SourceHashB { get; init; }

    /// <summary>Added, removed and changed entries</summary>
    public IReadOnlyList<LexEntryDiff> Entries { get; init; } = [];

    /// <summary>Added, removed and changed sources</summary>
    public IReadOnlyList<LexSourceDiff> Sources { get; init; } = [];

    /// <summary>Added and removed lookups and value keys of the lookup index</summary>
    public IReadOnlyList<LexIndexDiff> Index { get; init; } = [];
}
