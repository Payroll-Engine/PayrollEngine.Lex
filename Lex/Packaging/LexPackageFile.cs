namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// File of a satellite in the lex package manifest (below <c>satellites/&lt;name&gt;/files/</c>)
/// </summary>
public sealed class LexPackageFile
{
    /// <summary>Path relative to the package root, separator <c>/</c></summary>
    public string Path { get; init; }

    /// <summary>SHA-256 of the file content, 64 lower-case hex characters</summary>
    public string Sha256 { get; init; }

    /// <summary>Exact file size in bytes</summary>
    public long Size { get; init; }

    /// <summary>Content file or evidence document</summary>
    public LexFileKind Kind { get; init; }
}
