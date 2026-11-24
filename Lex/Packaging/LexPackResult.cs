using System.Collections.Generic;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Result of <see cref="LexPackageBuilder.PackAsync"/>
/// </summary>
public sealed class LexPackResult
{
    /// <summary>No finding: the package was written (or, in a dry run, would be written)</summary>
    public bool Succeeded => Findings == null || Findings.Count == 0;

    /// <summary>All findings, not only the first</summary>
    public IReadOnlyList<LexPackFinding> Findings { get; init; } = [];

    /// <summary>Notes that do not reject the declaration (e.g. omitted files ignored for evidence level snapshot)</summary>
    public IReadOnlyList<string> Notices { get; init; } = [];

    /// <summary>Manifest of the package, null when the declaration was rejected</summary>
    public LexPackageManifest Manifest { get; init; }

    /// <summary>Path of the package file; in a dry run the path that would be written</summary>
    public string PackagePath { get; init; }

    /// <summary>SHA-256 of the package file, null in a dry run</summary>
    public string PackageSha256 { get; init; }

    /// <summary>Size of the package file in bytes, 0 in a dry run</summary>
    public long PackageSize { get; init; }

    /// <summary>Snapshots of the satellites that could be read, by satellite name (entry and file counts of the output)</summary>
    public IReadOnlyDictionary<string, Snapshot> Snapshots { get; init; } = new Dictionary<string, Snapshot>();
}
