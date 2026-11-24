using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Reading and writing of the package JSON files. Writers are strict and deterministic (UTF-8 without BOM, LF,
/// two spaces, camelCase, fixed property order); readers ignore unknown properties when the format version is
/// supported and reject a newer format version.
/// </summary>
internal static partial class PackageJson
{
    /// <summary>Supported format version of all package files</summary>
    internal const int SchemaVersion = 1;

    [GeneratedRegex("^[0-9a-fA-F]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex Sha256Pattern();

    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Indented = true,
        IndentSize = 2,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>
    /// JSON bytes written by the action, with a final line feed
    /// </summary>
    internal static byte[] Write(Action<Utf8JsonWriter> write)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            write(writer);
        }
        buffer.WriteByte((byte)'\n');
        return buffer.ToArray();
    }

    /// <summary>
    /// The bytes without a leading UTF-8 byte order mark
    /// </summary>
    internal static ReadOnlyMemory<byte> WithoutBom(byte[] bytes) =>
        bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF
            ? bytes.AsMemory(3)
            : bytes.AsMemory();

    /// <summary>
    /// Parse JSON bytes (a byte order mark is skipped)
    /// </summary>
    /// <exception cref="PackageFormatException">No valid JSON object</exception>
    internal static JsonDocument Parse(ReadOnlySpan<byte> json, string fileName)
    {
        if (json.Length >= 3 && json[0] == 0xEF && json[1] == 0xBB && json[2] == 0xBF)
        {
            json = json[3..];
        }
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json.ToArray());
        }
        catch (JsonException exception)
        {
            throw new PackageFormatException($"{fileName} is no valid JSON: {exception.Message}", fileName);
        }
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            document.Dispose();
            throw new PackageFormatException($"{fileName} is no JSON object.", fileName);
        }
        return document;
    }

    /// <summary>
    /// Check the format version of a package file
    /// </summary>
    /// <exception cref="PackageFormatException">Missing, invalid or newer format version</exception>
    internal static int Schema(JsonElement root, string fileName)
    {
        if (!root.TryGetProperty("schema", out var schema) || schema.ValueKind != JsonValueKind.Number ||
            !schema.TryGetInt32(out var version) || version < 1)
        {
            throw new PackageFormatException($"{fileName}: missing or invalid format version (schema).", fileName);
        }
        if (version > SchemaVersion)
        {
            throw new PackageFormatException(
                $"{fileName}: newer package format {version}, update the console (supported: {SchemaVersion}).", fileName);
        }
        return version;
    }

    /// <summary>Required string property, a problem when missing or empty</summary>
    internal static string RequiredString(JsonElement element, string name, string path, List<string> problems)
    {
        var value = OptionalString(element, name, path, problems);
        if (string.IsNullOrEmpty(value) && !problems.Any(x => x.StartsWith(Join(path, name), StringComparison.Ordinal)))
        {
            problems.Add($"{Join(path, name)}: missing");
        }
        return value;
    }

    /// <summary>Optional string property, a problem when it is no string</summary>
    internal static string OptionalString(JsonElement element, string name, string path, List<string> problems)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }
        if (value.ValueKind != JsonValueKind.String)
        {
            problems.Add($"{Join(path, name)}: string expected");
            return null;
        }
        return value.GetString();
    }

    /// <summary>Required non-negative integer property</summary>
    internal static long RequiredSize(JsonElement element, string name, string path, List<string> problems)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number ||
            !value.TryGetInt64(out var number) || number < 0)
        {
            problems.Add($"{Join(path, name)}: non-negative integer expected");
            return 0;
        }
        return number;
    }

    /// <summary>Array property; a missing array is empty when optional, else a problem</summary>
    internal static IEnumerable<(JsonElement Element, string Path)> Array(JsonElement element, string name, string path,
        List<string> problems, bool required)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            if (required)
            {
                problems.Add($"{Join(path, name)}: missing");
            }
            return [];
        }
        if (value.ValueKind != JsonValueKind.Array)
        {
            problems.Add($"{Join(path, name)}: array expected");
            return [];
        }
        return value.EnumerateArray().Select((x, i) => (x, $"{Join(path, name)}[{i}]")).ToList();
    }

    /// <summary>Object property, null when missing (a problem when required)</summary>
    internal static JsonElement? Object(JsonElement element, string name, string path, List<string> problems, bool required)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            if (required)
            {
                problems.Add($"{Join(path, name)}: missing");
            }
            return null;
        }
        if (value.ValueKind != JsonValueKind.Object)
        {
            problems.Add($"{Join(path, name)}: object expected");
            return null;
        }
        return value;
    }

    /// <summary>JSON path of a property</summary>
    internal static string Join(string path, string name) =>
        string.IsNullOrEmpty(path) ? name : path + "." + name;

    /// <summary>A file hash: 64 hex characters</summary>
    internal static bool IsSha256(string value) =>
        value != null && Sha256Pattern().IsMatch(value);

    /// <summary>A prefixed hash: <c>sha256:</c> and 64 hex characters</summary>
    internal static bool IsPrefixedSha256(string value) =>
        value != null && value.StartsWith(ManifestHash.Prefix, StringComparison.OrdinalIgnoreCase) &&
        IsSha256(value[ManifestHash.Prefix.Length..]);

    /// <summary>Hashes are compared ignoring case</summary>
    internal static bool SameHash(string a, string b) =>
        string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Prefixed SHA-256 of a UTF-8 text, lower case</summary>
    internal static string HashText(string text) =>
        ManifestHash.OfBytes(Encoding.UTF8.GetBytes(text));

    /// <summary>Current UTC time in the format of the package files</summary>
    internal static string Timestamp(DateTime time) =>
        time.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

    /// <summary>Throw the collected problems</summary>
    /// <exception cref="PackageFormatException">At least one problem</exception>
    internal static void ThrowIfAny(List<string> problems, string fileName)
    {
        if (problems.Count == 0)
        {
            return;
        }
        throw new PackageFormatException($"{fileName} is invalid: {string.Join("; ", problems.Take(10))}" +
                                         (problems.Count > 10 ? $" (and {problems.Count - 10} more)" : string.Empty), fileName);
    }

    /// <summary>Write a file entry (path, sha256, size)</summary>
    internal static void WriteFile(Utf8JsonWriter writer, PackageFileEntry file)
    {
        writer.WriteStartObject();
        writer.WriteString("path", file.Path);
        writer.WriteString("sha256", file.Sha256?.ToLowerInvariant());
        writer.WriteNumber("size", file.Size);
        writer.WriteEndObject();
    }

    /// <summary>Read a file entry with path and hash checks</summary>
    internal static PackageFileEntry ReadFile(JsonElement element, string path, List<string> problems, PackageLimits limits)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            problems.Add($"{path}: object expected");
            return new PackageFileEntry();
        }
        var filePath = RequiredString(element, "path", path, problems);
        if (filePath != null)
        {
            var pathProblem = PackagePath.Problem(filePath, limits.MaxPathLength, limits.MaxSegmentLength);
            if (pathProblem != null)
            {
                problems.Add($"{path}.path '{filePath}': {pathProblem}");
            }
        }
        var sha = RequiredString(element, "sha256", path, problems);
        if (sha != null && !IsSha256(sha))
        {
            problems.Add($"{path}.sha256: 64 hex characters expected");
        }
        return new PackageFileEntry { Path = filePath, Sha256 = sha?.ToLowerInvariant(), Size = RequiredSize(element, "size", path, problems) };
    }
}
