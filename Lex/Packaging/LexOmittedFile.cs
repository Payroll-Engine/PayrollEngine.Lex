namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Evidence document of a satellite that is left out of a package with evidence level <c>evidence</c>
/// </summary>
public sealed class LexOmittedFile
{
    /// <summary>File name as listed in the snapshot</summary>
    public string FileName { get; init; }

    /// <summary>SHA-256 of the file, from the snapshot</summary>
    public string Sha256 { get; init; }

    /// <summary>Reason</summary>
    public string Reason { get; init; }
}
