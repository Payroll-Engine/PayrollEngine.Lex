using System.Collections.Generic;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Lookup of the lookup index
/// </summary>
public sealed class LexIndexLookup
{
    /// <summary>Lookup name as written in the regulation file</summary>
    public string Name { get; init; }

    /// <summary>Value keys in file order; a value without key is listed with its range value</summary>
    public List<string> Keys { get; init; } = [];
}
