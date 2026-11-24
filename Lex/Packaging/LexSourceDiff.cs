namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Difference of one declared source between two lex package versions
/// </summary>
public sealed class LexSourceDiff
{
    /// <summary>Source URL</summary>
    public string Url { get; init; }

    /// <summary>Added, removed or changed (description, legal basis, review rule or official flag)</summary>
    public LexDiffKind Kind { get; init; }
}
