namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Difference of the lookup index of a satellite between two lex package versions
/// </summary>
public sealed class LexIndexDiff
{
    /// <summary>Lookup name</summary>
    public string Lookup { get; init; }

    /// <summary>Value key; null when the lookup itself is added or removed</summary>
    public string Key { get; init; }

    /// <summary>Added or removed</summary>
    public LexDiffKind Kind { get; init; }
}
