namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Limits for reading and installing a package. The same limits apply when a package is written,
/// so every written package can be installed.
/// </summary>
public sealed class PackageLimits
{
    private const long MiB = 1024L * 1024L;
    private const long GiB = 1024L * MiB;

    /// <summary>Maximum size of the package file (also for downloads)</summary>
    public long MaxPackageBytes { get; init; }

    /// <summary>Maximum number of archive entries</summary>
    public int MaxEntries { get; init; }

    /// <summary>Maximum uncompressed size of one file</summary>
    public long MaxEntryBytes { get; init; }

    /// <summary>Maximum uncompressed size of all files</summary>
    public long MaxTotalBytes { get; init; }

    /// <summary>Maximum size of the package manifest</summary>
    public long MaxManifestBytes { get; init; }

    /// <summary>Maximum length of a relative path in characters</summary>
    public int MaxPathLength { get; init; }

    /// <summary>Maximum length of a path segment in characters</summary>
    public int MaxSegmentLength { get; init; }

    /// <summary>Limits of a lex package</summary>
    public static PackageLimits Lex { get; } = new()
    {
        MaxPackageBytes = 2 * GiB,
        MaxEntries = 20_000,
        MaxEntryBytes = 512 * MiB,
        MaxTotalBytes = 2 * GiB,
        MaxManifestBytes = 16 * MiB,
        MaxPathLength = 200,
        MaxSegmentLength = 128
    };

    /// <summary>Limits of a server package</summary>
    public static PackageLimits Server { get; } = new()
    {
        MaxPackageBytes = 1 * GiB,
        MaxEntries = 5_000,
        MaxEntryBytes = 256 * MiB,
        MaxTotalBytes = 1 * GiB,
        MaxManifestBytes = 16 * MiB,
        MaxPathLength = 200,
        MaxSegmentLength = 128
    };
}
