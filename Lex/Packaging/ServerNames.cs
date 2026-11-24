using System;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// File names, folder names and platforms of the server package format
/// </summary>
internal static class ServerNames
{
    /// <summary>File extension of a server package</summary>
    internal const string Extension = ".mcppkg";

    /// <summary>Manifest in the archive and in an installed version</summary>
    internal const string ManifestFileName = "mcp-package.json";

    /// <summary>Reserved: detached signature of the manifest</summary>
    internal const string SignatureFileName = "mcp-package.sig";

    /// <summary>Folder of the profiles</summary>
    internal const string ConfigFolder = "config";

    /// <summary>Folder of the program</summary>
    internal const string ServerFolder = "server";

    /// <summary>Folders checked by the self-test of an installation</summary>
    internal static readonly string[] SelfTestFolders = ["server", "context", "prompts", "schemas"];

    /// <summary>Supported runtime identifiers</summary>
    internal static readonly string[] Platforms = ["win-x64", "linux-x64", "osx-arm64"];

    /// <summary>Reserved entries that a reader ignores</summary>
    internal static bool IsReserved(string path) =>
        string.Equals(path, SignatureFileName, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(path, LexNames.DistributionFileName, StringComparison.OrdinalIgnoreCase);
}
