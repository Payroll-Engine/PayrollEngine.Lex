using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Manifest <c>mcp-package.json</c> of a server package: an installable, self-contained server program
/// </summary>
public sealed partial class ServerPackageManifest
{
    [GeneratedRegex(@"^\d+\.\d+$", RegexOptions.CultureInvariant)]
    private static partial Regex PlatformLinePattern();

    /// <summary>Format version, 1</summary>
    public int Schema { get; init; }

    /// <summary>Package identifier</summary>
    public string PackageId { get; init; }

    /// <summary>Package version</summary>
    public string Version { get; init; }

    /// <summary>Runtime identifier: <c>win-x64</c>, <c>linux-x64</c> or <c>osx-arm64</c></summary>
    public string Platform { get; init; }

    /// <summary>Major and minor version of the platform the package belongs to, e.g. <c>1.3</c></summary>
    public string PlatformLine { get; init; }

    /// <summary>Build time (ISO 8601 UTC)</summary>
    public string Created { get; init; }

    /// <summary>Path of the executable program, listed in <see cref="Files"/></summary>
    public string EntryPoint { get; init; }

    /// <summary>Profiles, at least one</summary>
    public List<ServerPackageProfile> Profiles { get; init; } = [];

    /// <summary>All package files except the manifest and the reserved entries, sorted by path</summary>
    public List<PackageFileEntry> Files { get; init; } = [];

    /// <summary>Content hash (<see cref="ComputeContentHash"/>)</summary>
    public string ContentHash { get; init; }

    /// <summary>
    /// Compute the content hash: <c>sha256:</c> and the lower-case hex SHA-256 of the UTF-8 text with the lines
    /// <c>platform:&lt;platform&gt;</c>, <c>entryPoint:&lt;entryPoint&gt;</c>, one line
    /// <c>profile:&lt;name&gt;:&lt;file&gt;</c> per profile sorted by name (ordinal) and one line
    /// <c>file:&lt;path&gt;:&lt;sha256&gt;</c> per file sorted by path (ordinal), each line ending with a line feed
    /// </summary>
    public string ComputeContentHash()
    {
        var text = new StringBuilder();
        text.Append("platform:").Append(Platform).Append('\n');
        text.Append("entryPoint:").Append(EntryPoint).Append('\n');
        foreach (var profile in (Profiles ?? []).OrderBy(x => x.Name, StringComparer.Ordinal))
        {
            text.Append("profile:").Append(profile.Name).Append(':').Append(profile.File).Append('\n');
        }
        foreach (var file in (Files ?? []).OrderBy(x => x.Path, StringComparer.Ordinal))
        {
            text.Append("file:").Append(file.Path).Append(':').Append(file.Sha256?.ToLowerInvariant()).Append('\n');
        }
        return PackageJson.HashText(text.ToString());
    }

    /// <summary>
    /// Parse a manifest. Unknown properties are ignored; a newer format version is rejected.
    /// </summary>
    /// <param name="json">Manifest bytes</param>
    /// <exception cref="PackageFormatException">The manifest is invalid</exception>
    public static ServerPackageManifest Parse(ReadOnlySpan<byte> json) =>
        Parse(json, PackageLimits.Server);

    /// <summary>
    /// Parse a manifest with the path limits of a package
    /// </summary>
    internal static ServerPackageManifest Parse(ReadOnlySpan<byte> json, PackageLimits limits)
    {
        const string fileName = ServerNames.ManifestFileName;
        using var document = PackageJson.Parse(json, fileName);
        var root = document.RootElement;
        var schema = PackageJson.Schema(root, fileName);
        var problems = new List<string>();

        var packageId = PackageJson.RequiredString(root, "packageId", null, problems);
        if (packageId != null && (!Packaging.PackageId.IsValid(packageId) || PackagePath.SegmentProblem(packageId) != null))
        {
            problems.Add($"packageId '{packageId}' is invalid");
        }
        var version = PackageJson.RequiredString(root, "version", null, problems);
        if (version != null && (!PackageVersion.TryParse(version, out _) || PackagePath.SegmentProblem(version) != null))
        {
            problems.Add($"version '{version}' is invalid");
        }
        var platform = PackageJson.RequiredString(root, "platform", null, problems);
        if (platform != null && !ServerNames.Platforms.Contains(platform, StringComparer.Ordinal))
        {
            problems.Add($"platform '{platform}': {string.Join(", ", ServerNames.Platforms)} expected");
        }
        var platformLine = PackageJson.RequiredString(root, "platformLine", null, problems);
        if (platformLine != null && !PlatformLinePattern().IsMatch(platformLine))
        {
            problems.Add($"platformLine '{platformLine}': Major.Minor expected");
        }
        var created = PackageJson.RequiredString(root, "created", null, problems);
        if (created != null && !DateTime.TryParseExact(created, "yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out _))
        {
            problems.Add($"created '{created}': yyyy-MM-ddTHH:mm:ssZ expected");
        }
        var entryPoint = PackageJson.RequiredString(root, "entryPoint", null, problems);

        var files = new List<PackageFileEntry>();
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (element, path) in PackageJson.Array(root, "files", null, problems, required: true))
        {
            var file = PackageJson.ReadFile(element, path, problems, limits);
            if (file.Path == null)
            {
                continue;
            }
            if (!paths.Add(file.Path))
            {
                problems.Add($"{path}.path '{file.Path}': listed twice");
            }
            else if (string.Equals(file.Path, fileName, StringComparison.OrdinalIgnoreCase) || ServerNames.IsReserved(file.Path))
            {
                problems.Add($"{path}.path '{file.Path}': reserved name");
            }
            files.Add(file);
        }

        var profiles = new List<ServerPackageProfile>();
        var profileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (element, path) in PackageJson.Array(root, "profiles", null, problems, required: true))
        {
            var profile = new ServerPackageProfile
            {
                Name = PackageJson.RequiredString(element, "name", path, problems),
                File = PackageJson.RequiredString(element, "file", path, problems),
                Description = PackageJson.RequiredString(element, "description", path, problems)
            };
            profiles.Add(profile);
            if (profile.Name != null && (PackagePath.SegmentProblem(profile.Name) != null || !profileNames.Add(profile.Name)))
            {
                problems.Add($"{path}.name '{profile.Name}': invalid or listed twice");
            }
            if (profile.File != null && !profile.File.StartsWith(ServerNames.ConfigFolder + "/", StringComparison.Ordinal))
            {
                problems.Add($"{path}.file '{profile.File}': path below {ServerNames.ConfigFolder}/ expected");
            }
            else if (profile.File != null && !paths.Contains(profile.File))
            {
                problems.Add($"{path}.file '{profile.File}': not listed in files");
            }
        }
        if (profiles.Count == 0 && !problems.Any(x => x.StartsWith("profiles", StringComparison.Ordinal)))
        {
            problems.Add("profiles: at least one profile expected");
        }
        if (entryPoint != null && !paths.Contains(entryPoint))
        {
            problems.Add($"entryPoint '{entryPoint}': not listed in files");
        }

        var contentHash = PackageJson.RequiredString(root, "contentHash", null, problems);
        if (contentHash != null && !PackageJson.IsPrefixedSha256(contentHash))
        {
            problems.Add("contentHash: sha256: and 64 hex characters expected");
        }
        PackageJson.ThrowIfAny(problems, fileName);

        return new ServerPackageManifest
        {
            Schema = schema,
            PackageId = packageId,
            Version = version,
            Platform = platform,
            PlatformLine = platformLine,
            Created = created,
            EntryPoint = entryPoint,
            Profiles = profiles,
            Files = files,
            ContentHash = contentHash?.ToLowerInvariant()
        };
    }

    /// <summary>
    /// Create the manifest of a build folder: every file below the folder except the manifest and the reserved
    /// entries, with hash and size, sorted by path
    /// </summary>
    /// <param name="directory">Build folder with <c>server/</c>, <c>config/</c> and the optional folders</param>
    /// <param name="packageId">Package identifier</param>
    /// <param name="version">Package version</param>
    /// <param name="platform">Runtime identifier</param>
    /// <param name="platformLine">Major and minor version of the platform</param>
    /// <param name="entryPoint">Path of the executable program</param>
    /// <param name="profiles">Profiles</param>
    /// <param name="created">Build time</param>
    /// <exception cref="PackageFormatException">The folder or a value violates a rule</exception>
    public static ServerPackageManifest Create(string directory, string packageId, string version, string platform,
        string platformLine, string entryPoint, IEnumerable<ServerPackageProfile> profiles, DateTime created)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        var root = new DirectoryInfo(Path.GetFullPath(directory));
        if (!root.Exists)
        {
            throw new DirectoryNotFoundException($"Folder '{directory}' not found.");
        }
        var limits = PackageLimits.Server;
        var files = new List<PackageFileEntry>();
        var pending = new Stack<DirectoryInfo>([root]);
        while (pending.Count > 0)
        {
            var folder = pending.Pop();
            if (FileSystemLinks.IsLink(folder))
            {
                throw new PackageFormatException($"Folder '{folder.FullName}' is a link.");
            }
            foreach (var file in folder.EnumerateFiles())
            {
                var relative = Path.GetRelativePath(root.FullName, file.FullName).Replace(Path.DirectorySeparatorChar, '/');
                if (folder.FullName == root.FullName &&
                    (string.Equals(relative, ServerNames.ManifestFileName, StringComparison.OrdinalIgnoreCase) ||
                     ServerNames.IsReserved(relative)))
                {
                    continue;
                }
                if (FileSystemLinks.IsLink(file))
                {
                    throw new PackageFormatException($"File '{relative}' is a link.", relative);
                }
                var problem = PackagePath.Problem(relative, limits.MaxPathLength, limits.MaxSegmentLength);
                if (problem != null)
                {
                    throw new PackageFormatException($"File '{relative}': {problem}", relative);
                }
                files.Add(new PackageFileEntry { Path = relative, Sha256 = Lex.ContentHash.FileHash(file.FullName), Size = file.Length });
            }
            foreach (var child in folder.EnumerateDirectories())
            {
                pending.Push(child);
            }
        }
        files.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));

        var manifest = new ServerPackageManifest
        {
            Schema = PackageJson.SchemaVersion,
            PackageId = packageId,
            Version = version,
            Platform = platform,
            PlatformLine = platformLine,
            Created = PackageJson.Timestamp(created),
            EntryPoint = entryPoint,
            Profiles = profiles?.ToList() ?? [],
            Files = files
        };
        return Parse(manifest.WithContentHash().ToBytes(), limits);
    }

    /// <summary>
    /// Deterministic JSON bytes (UTF-8 without byte order mark, two spaces, line feeds)
    /// </summary>
    public byte[] ToBytes() =>
        PackageJson.Write(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("schema", Schema);
            writer.WriteString("packageId", PackageId);
            writer.WriteString("version", Version);
            writer.WriteString("platform", Platform);
            writer.WriteString("platformLine", PlatformLine);
            writer.WriteString("created", Created);
            writer.WriteString("entryPoint", EntryPoint);
            writer.WriteStartArray("profiles");
            foreach (var profile in Profiles ?? [])
            {
                writer.WriteStartObject();
                writer.WriteString("name", profile.Name);
                writer.WriteString("file", profile.File);
                writer.WriteString("description", profile.Description);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteStartArray("files");
            foreach (var file in (Files ?? []).OrderBy(x => x.Path, StringComparer.Ordinal))
            {
                PackageJson.WriteFile(writer, file);
            }
            writer.WriteEndArray();
            writer.WriteString("contentHash", ContentHash);
            writer.WriteEndObject();
        });

    /// <summary>
    /// Self-test of an installation: every listed file below the given folders present with the same size and
    /// hash, no unlisted file and no link in these folders
    /// </summary>
    /// <param name="installDirectory">Installation folder (the folder of mcp-package.json)</param>
    /// <param name="folders">Folders to check, default <c>server</c>, <c>context</c>, <c>prompts</c> and <c>schemas</c></param>
    /// <returns>The problems, each naming the file; empty for a valid installation</returns>
    public IReadOnlyList<string> VerifyInstallation(string installDirectory, IEnumerable<string> folders = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(installDirectory);
        var directory = Path.GetFullPath(installDirectory);
        var checkedFolders = (folders ?? ServerNames.SelfTestFolders).ToList();
        var problems = new List<string>();
        var listed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Files ?? [])
        {
            if (!checkedFolders.Any(x => file.Path.StartsWith(x + "/", StringComparison.Ordinal)))
            {
                continue;
            }
            listed.Add(file.Path);
            var problem = PackageInstaller.CheckFile(directory, file, hash: true);
            if (problem != null)
            {
                problems.Add(problem);
            }
        }
        PackageInstaller.CheckFolder(directory, checkedFolders, listed, _ => false, problems);
        return problems;
    }

    /// <summary>
    /// Runtime identifier of this machine
    /// </summary>
    /// <returns><c>win-x64</c>, <c>linux-x64</c>, <c>osx-arm64</c>, or null for another platform</returns>
    public static string CurrentPlatform()
    {
        var architecture = RuntimeInformation.OSArchitecture;
        if (OperatingSystem.IsWindows() && architecture == Architecture.X64)
        {
            return "win-x64";
        }
        if (OperatingSystem.IsLinux() && architecture == Architecture.X64)
        {
            return "linux-x64";
        }
        if (OperatingSystem.IsMacOS() && architecture == Architecture.Arm64)
        {
            return "osx-arm64";
        }
        return null;
    }

    private ServerPackageManifest WithContentHash() =>
        new()
        {
            Schema = Schema,
            PackageId = PackageId,
            Version = Version,
            Platform = Platform,
            PlatformLine = PlatformLine,
            Created = Created,
            EntryPoint = EntryPoint,
            Profiles = Profiles,
            Files = Files,
            ContentHash = ComputeContentHash()
        };
}
