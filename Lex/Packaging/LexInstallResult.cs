using System.Collections.Generic;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Result of installing a lex package
/// </summary>
public sealed class LexInstallResult
{
    /// <summary>Outcome; <see cref="PackageInstallOutcome.DryRun"/> for a check without installation</summary>
    public PackageInstallOutcome Outcome { get; init; }

    /// <summary>Package manifest</summary>
    public LexPackageManifest Manifest { get; init; }

    /// <summary>Version folder; for a dry run the folder the installation would use</summary>
    public string Directory { get; init; }

    /// <summary>For a dry run: the outcome an installation would have</summary>
    public PackageInstallOutcome? ExpectedOutcome { get; init; }

    /// <summary>Problems while removing leftovers of earlier runs; they do not stop the installation</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];
}
