namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Evidence document left out of a package with evidence level <c>evidence</c> (declaration <c>omittedFiles</c>)
/// </summary>
public sealed class LexOmittedDeclaration
{
    /// <summary>Satellite name</summary>
    public string Satellite { get; init; }

    /// <summary>File name as listed in the snapshot</summary>
    public string FileName { get; init; }

    /// <summary>Reason, not empty</summary>
    public string Reason { get; init; }
}
