namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Base regulation of a lex package, from regulation-package.json of the base regulation
/// </summary>
public sealed class LexPackageRegulation
{
    /// <summary>Package identifier of the regulation (<c>packageId</c>)</summary>
    public string PackageId { get; init; }

    /// <summary>Regulation name (<c>regulationName</c>)</summary>
    public string Name { get; init; }
}
