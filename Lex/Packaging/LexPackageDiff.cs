using System;
using System.Collections.Generic;
using System.Linq;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Difference between two lex package versions: satellites that are added, removed, changed or unchanged,
/// and for each satellite the entries, sources and lookup index entries that differ. The comparison reads the
/// snapshots and indexes only (no evidence documents), so the evidence level of a package does not matter.
/// The result is deterministic: every list is sorted (ordinal).
/// </summary>
public sealed class LexPackageDiff
{
    private LexPackageDiff(string packageId, string versionA, string versionB, IReadOnlyList<LexSatelliteDiff> satellites)
    {
        PackageId = packageId;
        VersionA = versionA;
        VersionB = versionB;
        Satellites = satellites;
    }

    /// <summary>Package identifier; <c>A -&gt; B</c> when the two packages have different identifiers</summary>
    public string PackageId { get; }

    /// <summary>Version of the first package</summary>
    public string VersionA { get; }

    /// <summary>Version of the second package</summary>
    public string VersionB { get; }

    /// <summary>The satellites of both versions sorted by name (ordinal), unchanged satellites included</summary>
    public IReadOnlyList<LexSatelliteDiff> Satellites { get; }

    /// <summary>
    /// Compare two package files
    /// </summary>
    /// <param name="a">First (older) package</param>
    /// <param name="b">Second (newer) package</param>
    /// <param name="satellite">Compare this satellite only (ignoring case), null for all satellites</param>
    /// <exception cref="ArgumentException">The satellite is in neither package</exception>
    /// <exception cref="PackageFormatException">A snapshot/index differs from the manifest or is invalid</exception>
    public static LexPackageDiff Compare(LexPackageArchive a, LexPackageArchive b, string satellite = null)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return Compare(new Side(a.Manifest, a.ReadSnapshot, a.ReadIndex), new Side(b.Manifest, b.ReadSnapshot, b.ReadIndex), satellite);
    }

    /// <summary>
    /// Compare two installed versions
    /// </summary>
    /// <param name="a">First (older) version</param>
    /// <param name="b">Second (newer) version</param>
    /// <param name="satellite">Compare this satellite only (ignoring case), null for all satellites</param>
    /// <exception cref="ArgumentException">The satellite is in neither version</exception>
    /// <exception cref="PackageFormatException">A version is not in state <c>Ok</c>, or a snapshot or index differs from the manifest</exception>
    public static LexPackageDiff Compare(InstalledLexPackage a, InstalledLexPackage b, string satellite = null)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return Compare(OpenSide(a), OpenSide(b), satellite);
    }

    private static Side OpenSide(InstalledLexPackage package)
    {
        if (package.State != InstalledPackageState.Ok || package.Manifest == null)
        {
            throw new PackageFormatException(
                $"Version {package.Version} of {package.PackageId} is not usable ({package.State}): {package.Reason}");
        }
        var directory = package.Directory;
        return new Side(package.Manifest,
            name => LexPackageRules.ParseSnapshot(LexPackageStore.ReadFile(directory, Satellite(package.Manifest, name).Snapshot),
                Satellite(package.Manifest, name).Snapshot.Path),
            name => LexRegulationIndex.Parse(LexPackageStore.ReadFile(directory, Satellite(package.Manifest, name).Index)));
    }

    private static LexPackageSatellite Satellite(LexPackageManifest manifest, string name) =>
        manifest.Satellites.First(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));

    private static LexPackageDiff Compare(Side a, Side b, string filter)
    {
        var namesA = a.Manifest.Satellites.Select(x => x.Name).ToList();
        var namesB = b.Manifest.Satellites.Select(x => x.Name).ToList();
        var names = namesA.Concat(namesB)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToList();
        if (!string.IsNullOrWhiteSpace(filter))
        {
            var selected = names.FirstOrDefault(x => string.Equals(x, filter, StringComparison.OrdinalIgnoreCase)) ??
                           throw new ArgumentException(
                               $"Unknown satellite '{filter}', available: {string.Join(", ", names)}.", nameof(filter));
            names = [selected];
        }

        var satellites = new List<LexSatelliteDiff>();
        foreach (var name in names)
        {
            var satelliteA = a.Manifest.Satellites.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            var satelliteB = b.Manifest.Satellites.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            satellites.Add(LexDiffComparer.Compare(name,
                satelliteA?.SourceHash, satelliteA == null ? null : a.ReadSnapshot(satelliteA.Name),
                satelliteA == null ? null : a.ReadIndex(satelliteA.Name),
                satelliteB?.SourceHash, satelliteB == null ? null : b.ReadSnapshot(satelliteB.Name),
                satelliteB == null ? null : b.ReadIndex(satelliteB.Name)));
        }

        var packageId = string.Equals(a.Manifest.PackageId, b.Manifest.PackageId, StringComparison.Ordinal)
            ? a.Manifest.PackageId
            : $"{a.Manifest.PackageId} -> {b.Manifest.PackageId}";
        return new LexPackageDiff(packageId, a.Manifest.Version, b.Manifest.Version, satellites);
    }

    /// <summary>One side of the comparison: manifest and readers of snapshot and index by satellite name</summary>
    private sealed record Side(
        LexPackageManifest Manifest,
        Func<string, Snapshot> ReadSnapshot,
        Func<string, LexRegulationIndex> ReadIndex);
}
