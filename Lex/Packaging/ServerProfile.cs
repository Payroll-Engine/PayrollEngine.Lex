using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Profile file <c>config/&lt;name&gt;.json</c> of a server package: the environment of a server configuration.
/// A profile never holds a secret value; secrets are named only.
/// </summary>
public sealed class ServerProfile
{
    /// <summary>Placeholder for the store folder in environment values</summary>
    private const string PackageStorePlaceholder = "${packageStore}";

    /// <summary>Placeholder for the installation folder in environment values</summary>
    private const string InstallDirectoryPlaceholder = "${installDirectory}";

    /// <summary>Format version, 1</summary>
    public int Schema { get; init; }

    /// <summary>Profile name, equal to the profile entry of the manifest</summary>
    public string Name { get; init; }

    /// <summary>Description of the profile</summary>
    public string Description { get; init; }

    /// <summary>Name of the server entry in the client configuration</summary>
    public string ServerName { get; init; }

    /// <summary>Environment variables; values may use <c>${packageStore}</c> and <c>${installDirectory}</c></summary>
    public Dictionary<string, string> Env { get; init; } = [];

    /// <summary>Names of environment variables whose value comes from the secret store of the operator</summary>
    public List<string> Secrets { get; init; } = [];

    /// <summary>
    /// Read a profile file. Unknown properties are ignored; a newer format version is rejected.
    /// </summary>
    /// <param name="path">Profile file</param>
    /// <exception cref="PackageFormatException">The profile is invalid or not readable</exception>
    public static ServerProfile Read(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fileName = Path.GetFileName(path);
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new PackageFormatException($"Profile {fileName} is not readable: {exception.Message}", fileName);
        }
        return Parse(bytes, fileName);
    }

    /// <summary>
    /// Parse profile bytes
    /// </summary>
    internal static ServerProfile Parse(ReadOnlySpan<byte> json, string fileName)
    {
        using var document = PackageJson.Parse(json, fileName);
        var root = document.RootElement;
        var schema = PackageJson.Schema(root, fileName);
        var problems = new List<string>();
        var env = new Dictionary<string, string>(StringComparer.Ordinal);
        var envElement = PackageJson.Object(root, "env", null, problems, required: true);
        if (envElement != null)
        {
            foreach (var property in envElement.Value.EnumerateObject())
            {
                if (property.Value.ValueKind != JsonValueKind.String)
                {
                    problems.Add($"env.{property.Name}: string expected");
                    continue;
                }
                env[property.Name] = property.Value.GetString();
            }
        }
        var secrets = new List<string>();
        foreach (var (element, path) in PackageJson.Array(root, "secrets", null, problems, required: false))
        {
            if (element.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(element.GetString()))
            {
                problems.Add($"{path}: string expected");
                continue;
            }
            secrets.Add(element.GetString());
        }
        var profile = new ServerProfile
        {
            Schema = schema,
            Name = PackageJson.RequiredString(root, "name", null, problems),
            Description = PackageJson.RequiredString(root, "description", null, problems),
            ServerName = PackageJson.RequiredString(root, "serverName", null, problems),
            Env = env,
            Secrets = secrets
        };
        PackageJson.ThrowIfAny(problems, fileName);
        return profile;
    }

    /// <summary>
    /// The environment with resolved placeholders; each secret is set to the secret placeholder
    /// </summary>
    /// <param name="packageStore">Store folder for <c>${packageStore}</c></param>
    /// <param name="installDirectory">Installation folder for <c>${installDirectory}</c></param>
    /// <param name="secretPlaceholder">Value written for each secret</param>
    public IReadOnlyDictionary<string, string> ResolveEnv(string packageStore, string installDirectory, string secretPlaceholder)
    {
        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, value) in Env ?? [])
        {
            result[name] = value?
                .Replace(PackageStorePlaceholder, packageStore ?? string.Empty, StringComparison.Ordinal)
                .Replace(InstallDirectoryPlaceholder, installDirectory ?? string.Empty, StringComparison.Ordinal);
        }
        foreach (var secret in (Secrets ?? []).Where(x => !string.IsNullOrWhiteSpace(x)))
        {
            result[secret] = secretPlaceholder;
        }
        return result;
    }
}
