namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// State of an installed package version
/// </summary>
public enum InstalledPackageState
{
    /// <summary>Installed and consistent</summary>
    Ok,

    /// <summary>The version folder has no installed.json (aborted installation); the version is not loaded</summary>
    Incomplete,

    /// <summary>The package manifest cannot be read</summary>
    Unreadable,

    /// <summary>A hash, size, file list or link check failed</summary>
    Damaged
}
