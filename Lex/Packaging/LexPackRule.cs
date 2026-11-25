namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Rule by which packing rejects a declaration
/// </summary>
public enum LexPackRule
{
    /// <summary>The declaration is missing, no valid JSON, violates the schema, has an unknown property or an invalid
    /// package identifier or version</summary>
    Declaration,

    /// <summary>regulation-package.json of the base or of a satellite is missing or has no packageId/regulationName</summary>
    Regulation,

    /// <summary>lex.json or snapshot.json of a satellite is missing or unreadable</summary>
    SnapshotMissing,

    /// <summary>lex.json, snapshot.json and the files of the .lex folder do not match (the snapshot verification,
    /// including the recomputed source hash)</summary>
    SnapshotStale,

    /// <summary>An entry of the snapshot is open</summary>
    OpenEntry,

    /// <summary>A content file is missing in the .lex folder, or with evidence level <c>evidence</c> an evidence document
    /// that is not listed as omitted</summary>
    FileMissing,

    /// <summary>An omitted file names an unknown satellite, a file not in the snapshot, a content file, or has no reason</summary>
    OmittedInvalid,

    /// <summary>The same file name with different hashes in the snapshot</summary>
    FileConflict,

    /// <summary>A satellite is declared twice, or two satellites have the same authority, regulation and validFrom</summary>
    Duplicate,

    /// <summary>A file or satellite name violates the package path rule, or a source is a link (the .lex folder,
    /// lex.json, snapshot.json, a file of the snapshot or the license file)</summary>
    Path,

    /// <summary>A package limit is exceeded</summary>
    Limit,

    /// <summary>A credential was detected in snapshot.json</summary>
    Credential,

    /// <summary>The package file exists already; published versions are immutable</summary>
    VersionExists
}
