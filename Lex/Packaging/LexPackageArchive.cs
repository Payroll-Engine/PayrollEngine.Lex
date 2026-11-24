using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Opened lex package file (<c>.lexpkg</c>). Opening checks the archive structure, the manifest and the limits;
/// <see cref="Verify"/> reads and hashes every file. A package is read without lex.json: the files are checked
/// against the manifest and against the snapshots, the snapshots are protected by their hash in the manifest
/// and by the content hash.
/// </summary>
public sealed class LexPackageArchive : IDisposable
{
    private readonly PackageArchiveReader reader;

    private LexPackageArchive(PackageArchiveReader reader, LexPackageManifest manifest, byte[] manifestBytes)
    {
        this.reader = reader;
        Manifest = manifest;
        ManifestBytes = manifestBytes;
    }

    /// <summary>The package manifest</summary>
    public LexPackageManifest Manifest { get; }

    /// <summary>SHA-256 of the package file, 64 lower-case hex characters</summary>
    public string Sha256 => reader.Sha256;

    /// <summary>Full path of the package file</summary>
    internal string Path => reader.Path;

    /// <summary>Manifest bytes as stored in the package</summary>
    internal byte[] ManifestBytes { get; }

    /// <summary>Archive reader</summary>
    internal PackageArchiveReader Reader => reader;

    /// <summary>
    /// Open a package file
    /// </summary>
    /// <param name="path">Package file</param>
    /// <param name="limits">Limits, default <see cref="PackageLimits.Lex"/></param>
    /// <exception cref="PackageFormatException">The package violates a rule or a limit</exception>
    public static LexPackageArchive Open(string path, PackageLimits limits = null)
    {
        limits ??= PackageLimits.Lex;
        var reader = PackageArchiveReader.Open(path, limits);
        try
        {
            var bytes = reader.ReadSmall(LexNames.ManifestFileName, limits.MaxManifestBytes);
            var manifest = LexPackageManifest.Parse(bytes, limits);
            reader.CheckListed(manifest.AllFiles().Select(x => x.File).ToList(), LexNames.ManifestFileName, LexNames.IsReserved);
            return new LexPackageArchive(reader, manifest, bytes);
        }
        catch
        {
            reader.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Verify the package: content hash recomputed from the manifest, every file read with size and hash,
    /// every file against the snapshot of its satellite, every content file packed, and with evidence level
    /// <c>evidence</c> every evidence document packed or listed as omitted
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>The problems; empty for a valid package</returns>
    public IReadOnlyList<string> Verify(CancellationToken cancellationToken = default)
    {
        var problems = new List<string>();
        if (!PackageJson.SameHash(Manifest.ComputeContentHash(), Manifest.ContentHash))
        {
            problems.Add("The content hash differs from the manifest.");
        }
        foreach (var (file, _, _) in Manifest.AllFiles())
        {
            try
            {
                reader.Copy(file, null, cancellationToken);
            }
            catch (PackageFormatException exception)
            {
                problems.Add(exception.Message);
            }
        }
        LexPackageRules.CheckSnapshots(Manifest, ReadSnapshot, problems);
        foreach (var satellite in Manifest.Satellites)
        {
            try
            {
                ReadIndex(satellite.Name);
            }
            catch (PackageFormatException exception)
            {
                problems.Add(exception.Message);
            }
        }
        return problems;
    }

    /// <summary>
    /// Read the snapshot of a satellite; its hash is checked against the manifest
    /// </summary>
    /// <param name="satellite">Satellite name</param>
    /// <exception cref="ArgumentException">Unknown satellite</exception>
    /// <exception cref="PackageFormatException">The snapshot differs from the manifest or is invalid</exception>
    public Snapshot ReadSnapshot(string satellite) =>
        ReadSnapshot(Satellite(satellite));

    /// <summary>
    /// Read the lookup index of a satellite; its hash is checked against the manifest
    /// </summary>
    /// <param name="satellite">Satellite name</param>
    /// <exception cref="ArgumentException">Unknown satellite</exception>
    /// <exception cref="PackageFormatException">The index differs from the manifest or is invalid</exception>
    public LexRegulationIndex ReadIndex(string satellite)
    {
        var entry = Satellite(satellite);
        return LexRegulationIndex.Parse(reader.ReadFile(entry.Index));
    }

    private Snapshot ReadSnapshot(LexPackageSatellite satellite) =>
        LexPackageRules.ParseSnapshot(reader.ReadFile(satellite.Snapshot), satellite.Snapshot.Path);

    private LexPackageSatellite Satellite(string satellite) =>
        Manifest.Satellites.FirstOrDefault(x => string.Equals(x.Name, satellite, StringComparison.OrdinalIgnoreCase)) ??
        throw new ArgumentException(
            $"Unknown satellite '{satellite}', available: {string.Join(", ", Manifest.Satellites.Select(x => x.Name))}.",
            nameof(satellite));

    /// <inheritdoc />
    public void Dispose() => reader.Dispose();
}
