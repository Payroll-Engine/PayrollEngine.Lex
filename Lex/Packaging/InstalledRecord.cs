namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Installation record <c>installed.json</c> of a package version; written as the last file of an installation,
/// it marks the version as installed. Not part of the content hash.
/// </summary>
public sealed class InstalledRecord
{
    /// <summary>File name of the record in the version folder</summary>
    internal const string FileName = "installed.json";

    /// <summary>Format version, 1</summary>
    public int Schema { get; init; }

    /// <summary>Package kind: <c>lex</c> or <c>mcp</c></summary>
    public string Kind { get; init; }

    /// <summary>Package identifier, from the manifest</summary>
    public string PackageId { get; init; }

    /// <summary>Package version, from the manifest</summary>
    public string Version { get; init; }

    /// <summary>Installation time (ISO 8601 UTC)</summary>
    public string Installed { get; init; }

    /// <summary>Installing tool and version, e.g. <c>pecmd LexInstall 1.3.1</c></summary>
    public string Tool { get; init; }

    /// <summary>File name of the package, never a path or URL</summary>
    public string PackageFile { get; init; }

    /// <summary>SHA-256 of the package file (64 lower-case hex characters)</summary>
    public string PackageSha256 { get; init; }

    /// <summary>Content hash from the manifest</summary>
    public string ContentHash { get; init; }

    /// <summary>Evidence level (<c>snapshot</c> or <c>evidence</c>); lex packages only</summary>
    public string Evidence { get; init; }

    /// <summary>Runtime identifier; server packages only</summary>
    public string Platform { get; init; }

    /// <summary>Origin of the package: <c>file</c> or <c>download</c>; a URL is never stored</summary>
    public string Source { get; init; }

    /// <summary>Origin of a local package file</summary>
    internal const string SourceFile = "file";

    /// <summary>Origin of a downloaded package file</summary>
    internal const string SourceDownload = "download";

    /// <summary>
    /// Deterministic JSON bytes
    /// </summary>
    internal byte[] ToBytes() =>
        PackageJson.Write(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("schema", Schema);
            writer.WriteString("kind", Kind);
            writer.WriteString("packageId", PackageId);
            writer.WriteString("version", Version);
            writer.WriteString("installed", Installed);
            writer.WriteString("tool", Tool);
            writer.WriteString("packageFile", PackageFile);
            writer.WriteString("packageSha256", PackageSha256);
            writer.WriteString("contentHash", ContentHash);
            if (Evidence != null)
            {
                writer.WriteString("evidence", Evidence);
            }
            if (Platform != null)
            {
                writer.WriteString("platform", Platform);
            }
            writer.WriteString("source", Source);
            writer.WriteEndObject();
        });

    /// <summary>
    /// Parse a record
    /// </summary>
    /// <exception cref="PackageFormatException">The record is invalid</exception>
    internal static InstalledRecord Parse(System.ReadOnlySpan<byte> json)
    {
        using var document = PackageJson.Parse(json, FileName);
        var root = document.RootElement;
        var schema = PackageJson.Schema(root, FileName);
        var problems = new System.Collections.Generic.List<string>();
        var record = new InstalledRecord
        {
            Schema = schema,
            Kind = PackageJson.RequiredString(root, "kind", null, problems),
            PackageId = PackageJson.RequiredString(root, "packageId", null, problems),
            Version = PackageJson.RequiredString(root, "version", null, problems),
            Installed = PackageJson.RequiredString(root, "installed", null, problems),
            Tool = PackageJson.RequiredString(root, "tool", null, problems),
            PackageFile = PackageJson.RequiredString(root, "packageFile", null, problems),
            PackageSha256 = PackageJson.RequiredString(root, "packageSha256", null, problems),
            ContentHash = PackageJson.RequiredString(root, "contentHash", null, problems),
            Evidence = PackageJson.OptionalString(root, "evidence", null, problems),
            Platform = PackageJson.OptionalString(root, "platform", null, problems),
            Source = PackageJson.RequiredString(root, "source", null, problems)
        };
        PackageJson.ThrowIfAny(problems, FileName);
        return record;
    }
}
