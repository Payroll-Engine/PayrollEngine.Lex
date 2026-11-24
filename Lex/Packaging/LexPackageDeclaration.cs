using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Declaration <c>lex-package.json</c> in the repository, next to <c>regulation-package.json</c> of the base
/// regulation. Written by hand and read strictly: an unknown property is an error. Paths may contain <c>..</c> and
/// use <c>\</c> or <c>/</c>; they are normalized to <c>/</c>. Absolute paths are not permitted.
/// </summary>
public sealed class LexPackageDeclaration
{
    /// <summary>Manifest resource name of lex-package.schema.json (LogicalName in the project file)</summary>
    private const string SchemaResourceName = "PayrollEngine.Lex.lex-package.schema.json";

    private static readonly Lazy<string> SchemaText = new(LoadSchema);

    private static readonly HashSet<string> Properties = new(StringComparer.Ordinal)
    {
        "$schema", "schema", "packageId", "version", "regulation", "satelliteRoot", "satellites", "evidence",
        "omittedFiles", "license"
    };

    private static readonly HashSet<string> OmittedProperties = new(StringComparer.Ordinal)
    {
        "satellite", "fileName", "reason"
    };

    /// <summary>Format version, 1</summary>
    public int Schema { get; init; }

    /// <summary>Package identifier</summary>
    public string PackageId { get; init; }

    /// <summary>Package version</summary>
    public string Version { get; init; }

    /// <summary>Path of regulation-package.json of the base regulation, relative to the declaration; default
    /// <c>regulation-package.json</c></summary>
    public string Regulation { get; init; }

    /// <summary>Folder of the satellite folders, relative to the declaration; default <c>..</c></summary>
    public string SatelliteRoot { get; init; }

    /// <summary>Names of the satellite folders</summary>
    public List<string> Satellites { get; init; } = [];

    /// <summary>Evidence level; default <see cref="LexEvidenceLevel.Snapshot"/></summary>
    public LexEvidenceLevel Evidence { get; init; }

    /// <summary>Evidence documents left out individually (evidence level <c>evidence</c> only)</summary>
    public List<LexOmittedDeclaration> OmittedFiles { get; init; } = [];

    /// <summary>Path of a license file, relative to the declaration; packed as <c>LICENSE.txt</c></summary>
    public string License { get; init; }

    /// <summary>
    /// Read a declaration
    /// </summary>
    /// <param name="path">Path of the declaration</param>
    /// <exception cref="PackageFormatException">The declaration is missing or invalid</exception>
    public static LexPackageDeclaration Read(string path)
    {
        var declaration = TryRead(path, out var problems);
        if (declaration == null)
        {
            throw new PackageFormatException($"{Path.GetFileName(path)} is invalid: {string.Join("; ", problems)}");
        }
        return declaration;
    }

    /// <summary>
    /// JSON schema of the declaration (<c>https://payrollengine.org/schemas/lex-package/v1.json</c>)
    /// </summary>
    public static string SchemaJson => SchemaText.Value;

    /// <summary>
    /// Read a declaration and collect all problems
    /// </summary>
    /// <returns>The declaration, null when there is a problem</returns>
    internal static LexPackageDeclaration TryRead(string path, out List<string> problems)
    {
        problems = [];
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException
                                              or NotSupportedException)
        {
            problems.Add($"cannot read the declaration: {exception.Message}");
            return null;
        }

        JsonDocument document;
        try
        {
            document = PackageJson.Parse(bytes, LexNames.ManifestFileName);
        }
        catch (PackageFormatException exception)
        {
            problems.Add(exception.Message);
            return null;
        }

        using (document)
        {
            var root = document.RootElement;
            foreach (var property in root.EnumerateObject().Where(x => !Properties.Contains(x.Name)))
            {
                problems.Add($"unknown property '{property.Name}'");
            }

            var schema = 0;
            if (!root.TryGetProperty("schema", out var schemaElement) || schemaElement.ValueKind != JsonValueKind.Number ||
                !schemaElement.TryGetInt32(out schema) || schema != PackageJson.SchemaVersion)
            {
                problems.Add($"schema: {PackageJson.SchemaVersion} expected");
            }

            var packageId = PackageJson.RequiredString(root, "packageId", null, problems);
            if (packageId != null && !Packaging.PackageId.IsValid(packageId))
            {
                problems.Add($"packageId '{packageId}' is invalid");
            }
            var version = PackageJson.RequiredString(root, "version", null, problems);
            if (version != null && !PackageVersion.TryParse(version, out _))
            {
                problems.Add($"version '{version}' is invalid");
            }

            var regulation = RelativePath(root, "regulation", problems);
            var satelliteRoot = RelativePath(root, "satelliteRoot", problems);
            var license = RelativePath(root, "license", problems);

            var satellites = new List<string>();
            var satelliteItems = PackageJson.Array(root, "satellites", null, problems, required: true).ToList();
            if (satelliteItems.Count == 0 && root.TryGetProperty("satellites", out var satellitesElement) &&
                satellitesElement.ValueKind == JsonValueKind.Array)
            {
                problems.Add("satellites: at least one satellite expected");
            }
            foreach (var (item, itemPath) in satelliteItems)
            {
                if (item.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(item.GetString()))
                {
                    problems.Add($"{itemPath}: satellite name expected");
                    continue;
                }
                satellites.Add(item.GetString());
            }

            var evidence = LexEvidenceLevel.Snapshot;
            var evidenceText = PackageJson.OptionalString(root, "evidence", null, problems);
            if (evidenceText != null)
            {
                var level = LexNames.EvidenceLevel(evidenceText);
                if (level == null)
                {
                    problems.Add($"evidence '{evidenceText}': snapshot or evidence expected");
                }
                evidence = level ?? LexEvidenceLevel.Snapshot;
            }

            var omitted = new List<LexOmittedDeclaration>();
            foreach (var (item, itemPath) in PackageJson.Array(root, "omittedFiles", null, problems, required: false))
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    problems.Add($"{itemPath}: object expected");
                    continue;
                }
                foreach (var property in item.EnumerateObject().Where(x => !OmittedProperties.Contains(x.Name)))
                {
                    problems.Add($"{itemPath}: unknown property '{property.Name}'");
                }
                omitted.Add(new LexOmittedDeclaration
                {
                    Satellite = PackageJson.OptionalString(item, "satellite", itemPath, problems),
                    FileName = PackageJson.OptionalString(item, "fileName", itemPath, problems),
                    Reason = PackageJson.OptionalString(item, "reason", itemPath, problems)
                });
            }

            if (problems.Count > 0)
            {
                return null;
            }
            return new LexPackageDeclaration
            {
                Schema = schema,
                PackageId = packageId,
                Version = version,
                Regulation = regulation,
                SatelliteRoot = satelliteRoot,
                Satellites = satellites,
                Evidence = evidence,
                OmittedFiles = omitted,
                License = license
            };
        }
    }

    /// <summary>Optional relative path property, normalized to forward slashes</summary>
    private static string RelativePath(JsonElement root, string name, List<string> problems)
    {
        var value = PackageJson.OptionalString(root, name, null, problems);
        if (value == null)
        {
            return null;
        }
        var normalized = value.Replace('\\', '/');
        if (string.IsNullOrWhiteSpace(normalized) || normalized.StartsWith('/') || Path.IsPathRooted(value) ||
            (normalized.Length >= 2 && char.IsAsciiLetter(normalized[0]) && normalized[1] == ':'))
        {
            problems.Add($"{name} '{value}': relative path expected");
            return null;
        }
        return normalized;
    }

    private static string LoadSchema()
    {
        using var stream = typeof(LexPackageDeclaration).Assembly.GetManifestResourceStream(SchemaResourceName) ??
                           throw new InvalidOperationException($"Missing embedded resource {SchemaResourceName}");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
