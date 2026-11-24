namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Installed version of a server package in the package store
/// </summary>
public sealed class InstalledServerPackage
{
    /// <summary>Package identifier (from the manifest, the folder name when the manifest is not readable)</summary>
    public string PackageId { get; init; }

    /// <summary>Package version (from the manifest, the folder name when the manifest is not readable)</summary>
    public string Version { get; init; }

    /// <summary>Version folder</summary>
    public string Directory { get; init; }

    /// <summary>Package manifest, null when it is not readable</summary>
    public ServerPackageManifest Manifest { get; init; }

    /// <summary>Installation record, null when it is missing or not readable</summary>
    public InstalledRecord Record { get; init; }

    /// <summary>State of the version</summary>
    public InstalledPackageState State { get; init; }

    /// <summary>Reason of a state other than <see cref="InstalledPackageState.Ok"/></summary>
    public string Reason { get; init; }

    /// <summary>The version used when no version is given (<see cref="InstalledLexPackage.IsDefault"/>)</summary>
    public bool IsDefault { get; init; }

    /// <summary>Full path of the executable program, null without manifest</summary>
    public string EntryPointPath =>
        Manifest?.EntryPoint == null || Directory == null
            ? null
            : System.IO.Path.GetFullPath(System.IO.Path.Combine(Directory,
                Manifest.EntryPoint.Replace('/', System.IO.Path.DirectorySeparatorChar)));
}
