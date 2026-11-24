using System.Collections.Generic;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Regulation of the lookup index
/// </summary>
public sealed class LexIndexRegulation
{
    /// <summary>Regulation name</summary>
    public string Name { get; init; }

    /// <summary>Namespace, null when the regulation declares none</summary>
    public string Namespace { get; init; }

    /// <summary>Lookups of the regulation in file order</summary>
    public List<LexIndexLookup> Lookups { get; init; } = [];
}
