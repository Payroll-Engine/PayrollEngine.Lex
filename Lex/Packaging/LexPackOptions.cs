namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Options of <see cref="LexPackageBuilder.PackAsync"/>
/// </summary>
public sealed class LexPackOptions
{
    /// <summary>Path of the declaration lex-package.json</summary>
    public string DeclarationPath { get; init; }

    /// <summary>Output folder; default <c>nupkgs</c> next to the declaration</summary>
    public string OutputDirectory { get; init; }

    /// <summary>Evidence level that overrides the declaration, null to keep it</summary>
    public LexEvidenceLevel? Evidence { get; init; }

    /// <summary>Run all checks without writing</summary>
    public bool DryRun { get; init; }

    /// <summary>Tool recorded in the manifest, e.g. <c>pecmd LexPack 1.3.1</c>; default the library name and version</summary>
    public string Tool { get; init; }

    /// <summary>Limits, default <see cref="PackageLimits.Lex"/></summary>
    public PackageLimits Limits { get; init; }
}
