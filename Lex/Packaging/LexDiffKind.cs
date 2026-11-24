namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Kind of a difference between two lex package versions
/// </summary>
public enum LexDiffKind
{
    /// <summary>No difference</summary>
    Unchanged,

    /// <summary>Only in the second version</summary>
    Added,

    /// <summary>Only in the first version</summary>
    Removed,

    /// <summary>In both versions with different content</summary>
    Changed
}
