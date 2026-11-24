namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Evidence level of a lex package (JSON <c>snapshot</c> or <c>evidence</c>)
/// </summary>
public enum LexEvidenceLevel
{
    /// <summary>snapshot.json, lookup index and all content files; no evidence documents</summary>
    Snapshot,

    /// <summary>Additionally all evidence documents, except the ones listed as omitted</summary>
    Evidence
}
