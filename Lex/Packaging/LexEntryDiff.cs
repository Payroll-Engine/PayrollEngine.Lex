using System.Collections.Generic;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Difference of one entry between two lex package versions
/// </summary>
public sealed class LexEntryDiff
{
    /// <summary>Entry key</summary>
    public string Key { get; init; }

    /// <summary>Added, removed or changed</summary>
    public LexDiffKind Kind { get; init; }

    /// <summary>
    /// The compared fields that differ, in a fixed order (<c>content</c>, <c>contentFile</c>, <c>contentMap</c>,
    /// <c>unit</c>, <c>sourceUrls</c>, <c>sourceLocation</c>, <c>sourceQuote</c>, <c>referenceYear</c>,
    /// <c>legalReference</c>, <c>documentRef</c>, <c>verification</c>, <c>open</c>); <c>contentFile</c> and
    /// <c>contentMap</c> name a changed file hash. Empty for an added or removed entry.
    /// </summary>
    public IReadOnlyList<string> Fields { get; init; } = [];

    /// <summary>Inline content in the first version, null when the entry is added or has no inline content</summary>
    public string ContentA { get; init; }

    /// <summary>Inline content in the second version, null when the entry is removed or has no inline content</summary>
    public string ContentB { get; init; }
}
