using System.Collections.Generic;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Result of installing a server package
/// </summary>
public sealed class ServerInstallResult
{
    /// <summary>Outcome; <see cref="PackageInstallOutcome.DryRun"/> for a check without installation</summary>
    public PackageInstallOutcome Outcome { get; init; }

    /// <summary>Package manifest</summary>
    public ServerPackageManifest Manifest { get; init; }

    /// <summary>Version folder; for a dry run the folder the installation would use</summary>
    public string Directory { get; init; }

    /// <summary>For a dry run: the outcome an installation would have</summary>
    public PackageInstallOutcome? ExpectedOutcome { get; init; }

    /// <summary>Notes that do not stop the installation. For <see cref="PackageInstallOutcome.Repaired"/> (also as
    /// expected outcome of a dry run) the first note is the first difference of the installed files; then the problems
    /// while removing leftovers of earlier runs</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];
}
