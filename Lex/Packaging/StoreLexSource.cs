using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Reads the snapshots of the lex packages installed in a package store, with the answer model of
/// <see cref="ILexSource"/> (<see cref="SnapshotLexInfo"/>). All versions are loaded once when the source is
/// created; versions without installation record are skipped, damaged or unreadable versions are listed with
/// their error. A version whose manifest identifier is already loaded from another version folder (e.g. folders
/// <c>2026.1</c> and <c>2026.1.0</c>) is not loaded and listed as damaged. The manifest identifier is <c>&lt;packageId&gt;@&lt;version&gt;/&lt;authority&gt;/&lt;regulation&gt;/&lt;validFrom&gt;</c>.
/// </summary>
public sealed class StoreLexSource : ILexSource
{
    private readonly List<LexManifestInfo> manifests = [];
    private readonly Dictionary<string, Loaded> loaded = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Load the installed lex packages of a store
    /// </summary>
    /// <param name="store">Lex package store</param>
    /// <param name="verifyOnLoad">Verify each version (all files except evidence documents) and treat a version
    /// with a problem as damaged; snapshots and indexes are always checked against the manifest</param>
    public StoreLexSource(LexPackageStore store, bool verifyOnLoad = true)
    {
        ArgumentNullException.ThrowIfNull(store);
        var packages = new List<InstalledLexPackage>();
        foreach (var package in store.List())
        {
            packages.Add(Load(store, package, verifyOnLoad));
        }
        Packages = packages;
    }

    /// <summary>The installed versions with state and reason; a version that failed to load is <c>Damaged</c></summary>
    public IReadOnlyList<InstalledLexPackage> Packages { get; }

    /// <summary>
    /// Source hash of a satellite snapshot
    /// </summary>
    /// <param name="manifestId">Manifest identifier</param>
    /// <returns>The source hash, null for an unknown manifest</returns>
    public string SourceHash(string manifestId) =>
        Find(manifestId)?.Snapshot.SourceHash;

    /// <summary>
    /// Lookup index of a satellite
    /// </summary>
    /// <param name="manifestId">Manifest identifier</param>
    /// <returns>The index, null for an unknown manifest</returns>
    public LexRegulationIndex Index(string manifestId) =>
        Find(manifestId)?.Index;

    /// <inheritdoc />
    public Task<IReadOnlyList<LexManifestInfo>> ListManifestsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<LexManifestInfo>>(manifests.ToList());

    /// <inheritdoc />
    public Task<LexManifestInfo> GetManifestAsync(string manifestId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Find(manifestId)?.Info);

    /// <inheritdoc />
    public Task<IReadOnlyList<LexEntryInfo>> GetEntriesAsync(string manifestId, CancellationToken cancellationToken = default)
    {
        var item = Find(manifestId);
        return Task.FromResult(item == null ? null : SnapshotLexInfo.EntryInfos(item.Snapshot, item.Info.Id, item.Info.ContentHash));
    }

    /// <inheritdoc />
    public async Task<LexEntryInfo> GetEntryAsync(string manifestId, string key, CancellationToken cancellationToken = default)
    {
        var entries = await GetEntriesAsync(manifestId, cancellationToken);
        return entries?.FirstOrDefault(x => string.Equals(x.Key, key, StringComparison.Ordinal));
    }

    /// <summary>
    /// Manifest identifier of a satellite in an installed version
    /// </summary>
    internal static string ManifestId(string packageId, string version, LexPackageSatellite satellite) =>
        $"{packageId}@{version}/{satellite.Authority}/{satellite.Regulation}/{satellite.ValidFrom}";

    private Loaded Find(string manifestId) =>
        string.IsNullOrWhiteSpace(manifestId) ? null : loaded.GetValueOrDefault(manifestId);

    private InstalledLexPackage Load(LexPackageStore store, InstalledLexPackage package, bool verify)
    {
        if (package.State == InstalledPackageState.Incomplete)
        {
            return package;
        }
        if (package.State != InstalledPackageState.Ok)
        {
            AddError(package, package.Reason);
            return package;
        }
        if (verify)
        {
            var problems = store.Verify(package, includeEvidence: false);
            if (problems.Count > 0)
            {
                return Damaged(package, problems[0]);
            }
        }

        var items = new List<Loaded>();
        foreach (var satellite in package.Manifest.Satellites)
        {
            try
            {
                var snapshot = LexPackageRules.ParseSnapshot(LexPackageStore.ReadFile(package.Directory, satellite.Snapshot),
                    satellite.Snapshot.Path);
                var index = LexRegulationIndex.Parse(LexPackageStore.ReadFile(package.Directory, satellite.Index));
                var id = ManifestId(package.PackageId, package.Version, satellite);
                items.Add(new Loaded(SnapshotLexInfo.ManifestInfo(snapshot, id, satellite.Name, package.Manifest.ContentHash),
                    snapshot, index));
            }
            catch (PackageFormatException exception)
            {
                return Damaged(package, exception.Message);
            }
        }
        var duplicate = items.FirstOrDefault(x => loaded.ContainsKey(x.Info.Id));
        if (duplicate != null)
        {
            return Damaged(package, $"Manifest {duplicate.Info.Id} is already loaded from another version folder.");
        }
        foreach (var item in items)
        {
            loaded.Add(item.Info.Id, item);
            manifests.Add(item.Info);
        }
        return package;
    }

    private InstalledLexPackage Damaged(InstalledLexPackage package, string reason)
    {
        AddError(package, reason);
        return new InstalledLexPackage
        {
            PackageId = package.PackageId,
            Version = package.Version,
            Directory = package.Directory,
            Manifest = package.Manifest,
            Record = package.Record,
            State = InstalledPackageState.Damaged,
            Reason = reason,
            IsDefault = false
        };
    }

    private void AddError(InstalledLexPackage package, string reason) =>
        manifests.Add(new LexManifestInfo
        {
            Id = $"{package.PackageId}@{package.Version}",
            Error = reason,
            SnapshotState = LexSnapshotState.Unreadable
        });

    private sealed record Loaded(LexManifestInfo Info, Snapshot Snapshot, LexRegulationIndex Index);
}
