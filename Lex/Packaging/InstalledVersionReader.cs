using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Reads the manifest and the installation record of a version folder and derives the state without checking
/// the files: <c>Incomplete</c> without installed.json, <c>Unreadable</c> when the manifest cannot be read,
/// <c>Damaged</c> for a link, an unreadable or different installation record or a wrong content hash.
/// </summary>
internal static class InstalledVersionReader
{
    /// <summary>Manifest values used by the reader</summary>
    internal readonly record struct ManifestValues<T>(T Manifest, string PackageId, string Version, string ContentHash,
        string ComputedContentHash);

    /// <summary>Result of reading a version folder</summary>
    internal sealed class Loaded<T>
    {
        internal string Directory { get; init; }
        internal string PackageId { get; set; }
        internal string Version { get; set; }
        internal T Manifest { get; set; }
        internal InstalledRecord Record { get; set; }
        internal InstalledPackageState State { get; set; }
        internal string Reason { get; set; }
    }

    /// <summary>
    /// Read a version folder
    /// </summary>
    /// <param name="directory">Version folder</param>
    /// <param name="packageFolder">Name of the package folder</param>
    /// <param name="manifestFileName">Manifest file name</param>
    /// <param name="kind">Package kind</param>
    /// <param name="limits">Package limits (manifest size)</param>
    /// <param name="parse">Parses the manifest; throws <see cref="PackageFormatException"/></param>
    internal static Loaded<T> Read<T>(string directory, string packageFolder, string manifestFileName, PackageKind kind,
        PackageLimits limits, Func<byte[], ManifestValues<T>> parse) where T : class
    {
        var loaded = new Loaded<T>
        {
            Directory = directory,
            PackageId = packageFolder,
            Version = Path.GetFileName(directory),
            State = InstalledPackageState.Ok
        };
        if (FileSystemLinks.IsLink(new DirectoryInfo(directory)))
        {
            return Fail(loaded, InstalledPackageState.Damaged, "The version folder is a link.");
        }

        // manifest
        var manifestInfo = new FileInfo(Path.Combine(directory, manifestFileName));
        ManifestValues<T> values = default;
        string manifestProblem = null;
        var manifestState = InstalledPackageState.Unreadable;
        if (!manifestInfo.Exists)
        {
            manifestProblem = $"{manifestFileName} is missing.";
        }
        else if (FileSystemLinks.IsLink(manifestInfo))
        {
            manifestProblem = $"{manifestFileName} is a link.";
            manifestState = InstalledPackageState.Damaged;
        }
        else if (manifestInfo.Length > limits.MaxManifestBytes)
        {
            manifestProblem = $"{manifestFileName} is larger than {limits.MaxManifestBytes} bytes.";
        }
        else
        {
            try
            {
                values = parse(File.ReadAllBytes(manifestInfo.FullName));
                loaded.Manifest = values.Manifest;
                loaded.PackageId = values.PackageId;
                loaded.Version = values.Version;
            }
            catch (Exception exception) when (exception is PackageFormatException or IOException or UnauthorizedAccessException)
            {
                manifestProblem = $"{manifestFileName} is not readable: {exception.Message}";
            }
        }

        // installation record
        var recordInfo = new FileInfo(Path.Combine(directory, InstalledRecord.FileName));
        if (!recordInfo.Exists)
        {
            return Fail(loaded, InstalledPackageState.Incomplete, $"{InstalledRecord.FileName} is missing.");
        }
        if (manifestProblem != null)
        {
            return Fail(loaded, manifestState, manifestProblem);
        }
        if (FileSystemLinks.IsLink(recordInfo))
        {
            return Fail(loaded, InstalledPackageState.Damaged, $"{InstalledRecord.FileName} is a link.");
        }
        try
        {
            loaded.Record = InstalledRecord.Parse(File.ReadAllBytes(recordInfo.FullName));
        }
        catch (Exception exception) when (exception is PackageFormatException or IOException or UnauthorizedAccessException)
        {
            return Fail(loaded, InstalledPackageState.Damaged, $"{InstalledRecord.FileName} is not readable: {exception.Message}");
        }

        var problem = RecordProblem(loaded.Record, kind, values.PackageId, values.Version, values.ContentHash);
        if (problem != null)
        {
            return Fail(loaded, InstalledPackageState.Damaged, problem);
        }
        if (!string.Equals(packageFolder, values.PackageId, StringComparison.OrdinalIgnoreCase) ||
            !SameVersion(Path.GetFileName(directory), values.Version))
        {
            return Fail(loaded, InstalledPackageState.Damaged, "The folder names differ from the package identifier or version of the manifest.");
        }
        if (!PackageJson.SameHash(values.ComputedContentHash, values.ContentHash))
        {
            return Fail(loaded, InstalledPackageState.Damaged, "The content hash differs from the manifest.");
        }
        return loaded;
    }

    /// <summary>
    /// Difference between an installation record and the manifest, null when they match
    /// </summary>
    internal static string RecordProblem(InstalledRecord record, PackageKind kind, string packageId, string version,
        string contentHash)
    {
        if (!string.Equals(record.Kind, PackageStore.KindName(kind), StringComparison.Ordinal))
        {
            return $"{InstalledRecord.FileName}: kind differs from the store folder.";
        }
        if (!string.Equals(record.PackageId, packageId, StringComparison.Ordinal) ||
            !string.Equals(record.Version, version, StringComparison.Ordinal))
        {
            return $"{InstalledRecord.FileName}: package identifier or version differs from the manifest.";
        }
        if (!PackageJson.SameHash(record.ContentHash, contentHash))
        {
            return $"{InstalledRecord.FileName}: content hash differs from the manifest.";
        }
        return null;
    }

    /// <summary>
    /// Index of the default version among versions of one package: the highest version without pre-release
    /// suffix in state <c>Ok</c>, otherwise the highest pre-release; -1 when none is <c>Ok</c>
    /// </summary>
    internal static int DefaultIndex(IReadOnlyList<(string Version, InstalledPackageState State)> versions)
    {
        var candidates = versions
            .Select((x, index) => (Index: index, x.State, Version: PackageVersion.TryParse(x.Version, out var v) ? v : null))
            .Where(x => x.State == InstalledPackageState.Ok && x.Version != null)
            .ToList();
        var release = candidates.Where(x => !x.Version.IsPrerelease).OrderByDescending(x => x.Version).FirstOrDefault();
        if (release.Version != null)
        {
            return release.Index;
        }
        var prerelease = candidates.OrderByDescending(x => x.Version).FirstOrDefault();
        return prerelease.Version != null ? prerelease.Index : -1;
    }

    /// <summary>
    /// Select a version: an explicit version by version order, otherwise the default version
    /// </summary>
    internal static T Select<T>(IReadOnlyList<T> packages, Func<T, string> version, Func<T, bool> isDefault, string wanted)
    {
        if (wanted == null)
        {
            return packages.FirstOrDefault(isDefault);
        }
        return packages.FirstOrDefault(x => SameVersion(version(x), wanted));
    }

    /// <summary>Two versions are equal by version order, or as text ignoring case</summary>
    internal static bool SameVersion(string a, string b) =>
        PackageVersion.TryParse(a, out var versionA) && PackageVersion.TryParse(b, out var versionB)
            ? versionA.Equals(versionB)
            : string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static Loaded<T> Fail<T>(Loaded<T> loaded, InstalledPackageState state, string reason)
    {
        loaded.State = state;
        loaded.Reason = reason;
        return loaded;
    }
}
