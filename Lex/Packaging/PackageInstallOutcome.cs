namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Result of a package installation
/// </summary>
public enum PackageInstallOutcome
{
    /// <summary>The version was not installed and is installed now</summary>
    Installed,

    /// <summary>The same version with the same content (and evidence level) is installed; nothing changed</summary>
    AlreadyInstalled,

    /// <summary>The same version with the same content but another evidence level was replaced</summary>
    Replaced,

    /// <summary>Dry run: the package was checked, nothing was written</summary>
    DryRun,

    /// <summary>The same version with the same content (and evidence level) is installed, but its files differ from
    /// the manifest; the version was replaced</summary>
    Repaired
}
