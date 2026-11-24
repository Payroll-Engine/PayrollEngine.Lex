namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// File of a package manifest
/// </summary>
public sealed class PackageFileEntry
{
    /// <summary>Path relative to the package root, separator <c>/</c></summary>
    public string Path { get; init; }

    /// <summary>SHA-256 of the file content, 64 lower-case hex characters</summary>
    public string Sha256 { get; init; }

    /// <summary>Exact file size in bytes</summary>
    public long Size { get; init; }
}
