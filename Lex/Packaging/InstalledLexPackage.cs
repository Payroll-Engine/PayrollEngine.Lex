namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Installed version of a lex package in the package store
/// </summary>
public sealed class InstalledLexPackage
{
    /// <summary>Package identifier (from the manifest, the folder name when the manifest is not readable)</summary>
    public string PackageId { get; init; }

    /// <summary>Package version (from the manifest, the folder name when the manifest is not readable)</summary>
    public string Version { get; init; }

    /// <summary>Version folder</summary>
    public string Directory { get; init; }

    /// <summary>Package manifest, null when it is not readable</summary>
    public LexPackageManifest Manifest { get; init; }

    /// <summary>Installation record, null when it is missing or not readable</summary>
    public InstalledRecord Record { get; init; }

    /// <summary>State of the version</summary>
    public InstalledPackageState State { get; init; }

    /// <summary>Reason of a state other than <see cref="InstalledPackageState.Ok"/></summary>
    public string Reason { get; init; }

    /// <summary>The version used when no version is given: the highest version without pre-release suffix,
    /// otherwise the highest pre-release; only versions in state <see cref="InstalledPackageState.Ok"/></summary>
    public bool IsDefault { get; init; }
}
