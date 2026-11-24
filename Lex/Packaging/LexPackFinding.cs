namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Reason why packing rejects a declaration
/// </summary>
public sealed class LexPackFinding
{
    /// <summary>Violated rule</summary>
    public LexPackRule Rule { get; init; }

    /// <summary>Satellite name, null for findings of the whole package</summary>
    public string Satellite { get; init; }

    /// <summary>Subject of the finding: file name, entry key or JSON path; never a secret value</summary>
    public string Subject { get; init; }

    /// <summary>Reason</summary>
    public string Message { get; init; }
}
