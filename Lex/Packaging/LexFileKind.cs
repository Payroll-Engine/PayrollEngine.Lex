namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Class of a snapshot file in a lex package (JSON <c>content</c> or <c>evidence</c>)
/// </summary>
public enum LexFileKind
{
    /// <summary>Named by an entry of the snapshot as content file (before <c>!</c> for archive entries) or content map;
    /// content files are values and are part of every evidence level</summary>
    Content,

    /// <summary>Any other file of the snapshot (evidence documents)</summary>
    Evidence
}
