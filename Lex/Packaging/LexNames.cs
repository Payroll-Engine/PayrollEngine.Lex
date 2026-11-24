using System;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// File names, folder names and JSON values of the lex package format
/// </summary>
internal static class LexNames
{
    /// <summary>File extension of a lex package</summary>
    internal const string Extension = ".lexpkg";

    /// <summary>Manifest in the archive and declaration in the repository</summary>
    internal const string ManifestFileName = "lex-package.json";

    /// <summary>Reserved: detached signature of the manifest</summary>
    internal const string SignatureFileName = "lex-package.sig";

    /// <summary>Reserved: distribution note (recipient)</summary>
    internal const string DistributionFileName = "distribution.json";

    /// <summary>License file in the archive</summary>
    internal const string LicenseFileName = "LICENSE.txt";

    /// <summary>Snapshot file of a satellite</summary>
    internal const string SnapshotFileName = "snapshot.json";

    /// <summary>Lookup index file of a satellite</summary>
    internal const string IndexFileName = "regulation-index.json";

    /// <summary>Folder of the satellites</summary>
    internal const string SatellitesFolder = "satellites";

    /// <summary>Folder of the files of a satellite</summary>
    internal const string FilesFolder = "files";

    /// <summary>Folder of a satellite in the archive</summary>
    internal static string SatellitePath(string satellite) => $"{SatellitesFolder}/{satellite}";

    /// <summary>Path of the snapshot of a satellite</summary>
    internal static string SnapshotPath(string satellite) => $"{SatellitePath(satellite)}/{SnapshotFileName}";

    /// <summary>Path of the lookup index of a satellite</summary>
    internal static string IndexPath(string satellite) => $"{SatellitePath(satellite)}/{IndexFileName}";

    /// <summary>Path of a file of a satellite</summary>
    internal static string FilePath(string satellite, string fileName) => $"{SatellitePath(satellite)}/{FilesFolder}/{fileName}";

    /// <summary>Reserved entries that a reader ignores</summary>
    internal static bool IsReserved(string path) =>
        string.Equals(path, SignatureFileName, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(path, DistributionFileName, StringComparison.OrdinalIgnoreCase);

    /// <summary>JSON value of an evidence level</summary>
    internal static string ToJson(LexEvidenceLevel level) =>
        level == LexEvidenceLevel.Evidence ? "evidence" : "snapshot";

    /// <summary>JSON value of a file kind</summary>
    internal static string ToJson(LexFileKind kind) =>
        kind == LexFileKind.Evidence ? "evidence" : "content";

    /// <summary>Evidence level of a JSON value, null for an unknown value</summary>
    internal static LexEvidenceLevel? EvidenceLevel(string value) =>
        value switch
        {
            "snapshot" => LexEvidenceLevel.Snapshot,
            "evidence" => LexEvidenceLevel.Evidence,
            _ => null
        };

    /// <summary>File kind of a JSON value, null for an unknown value</summary>
    internal static LexFileKind? FileKind(string value) =>
        value switch
        {
            "content" => LexFileKind.Content,
            "evidence" => LexFileKind.Evidence,
            _ => null
        };
}
