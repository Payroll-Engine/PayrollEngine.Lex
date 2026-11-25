using System.Security.Cryptography;
using System.Text;
using PayrollEngine.Lex.Packaging;
using Xunit;

namespace PayrollEngine.Lex.Tests;

public class ServerPackageTests
{
    private const string PackageId = "Example.Mcp.Server";
    private const string Platform = "linux-x64";

    private static string Build(string root, string profileJson = null)
    {
        var build = Path.Combine(root, "build");
        Directory.CreateDirectory(Path.Combine(build, "server"));
        Directory.CreateDirectory(Path.Combine(build, "config"));
        Directory.CreateDirectory(Path.Combine(build, "context"));
        File.WriteAllText(Path.Combine(build, "server", "Example.Mcp.Server"), "program");
        File.WriteAllText(Path.Combine(build, "context", "about.md"), "# About\n");
        File.WriteAllText(Path.Combine(build, "config", "read-only.json"), profileJson ??
            "{ \"schema\": 1, \"name\": \"read-only\", \"description\": \"Read access\", \"serverName\": \"example-server\", " +
            "\"env\": { \"Example__Store\": \"${packageStore}\", \"Example__Home\": \"${installDirectory}/context\" }, " +
            "\"secrets\": [ \"ExampleApiKey\" ] }");
        File.WriteAllText(Path.Combine(build, "LICENSE.txt"), "MIT\n");
        return build;
    }

    private static ServerPackageManifest Manifest(string build) =>
        ServerPackageManifest.Create(build, PackageId, "1.3.1", Platform, "1.3", "server/Example.Mcp.Server",
            [new ServerPackageProfile { Name = "read-only", File = "config/read-only.json", Description = "Read access" }],
            new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc));

    private static string Pack(string root, string build, ServerPackageManifest manifest)
    {
        var path = Path.Combine(root, "out", $"{PackageId}.1.3.1.{Platform}.mcppkg");
        var entries = new List<(string, byte[])> { ("mcp-package.json", manifest.ToBytes()) };
        entries.AddRange(manifest.Files.Select(x => (x.Path, File.ReadAllBytes(Path.Combine(build, x.Path)))));
        PackageFixture.WriteZip(path, entries);
        return path;
    }

    private static ServerPackageStore Store(PackageFixture f) =>
        new(PackageStore.Open(f.StoreRoot, rejectNetworkDrive: true)) { Platform = Platform };

    [Fact]
    public void Create_ListsFilesWithContentHash()
    {
        using var f = new PackageFixture();
        var build = Build(f.Root);

        var manifest = Manifest(build);

        Assert.Equal(["LICENSE.txt", "config/read-only.json", "context/about.md", "server/Example.Mcp.Server"],
            manifest.Files.Select(x => x.Path));
        Assert.Equal(manifest.ComputeContentHash(), manifest.ContentHash);
        Assert.Equal("2026-12-01T10:00:00Z", manifest.Created);
        Assert.Equal(manifest.ToBytes(), Manifest(build).ToBytes());
        var parsed = ServerPackageManifest.Parse(manifest.ToBytes());
        Assert.Equal(manifest.ContentHash, parsed.ContentHash);
    }

    [Fact]
    public void Create_EntryPointNotListed_IsRejected()
    {
        using var f = new PackageFixture();
        var build = Build(f.Root);

        Assert.Throws<PackageFormatException>(() => ServerPackageManifest.Create(build, PackageId, "1.3.1", Platform, "1.3",
            "server/missing", [new ServerPackageProfile { Name = "read-only", File = "config/read-only.json", Description = "x" }],
            DateTime.UtcNow));
    }

    [Fact]
    public async Task Install_VerifyAndUninstall()
    {
        using var f = new PackageFixture();
        var build = Build(f.Root);
        var package = Pack(f.Root, build, Manifest(build));
        var store = Store(f);

        var dryRun = await store.InstallAsync(package, null, "file", dryRun: true);
        Assert.Equal(PackageInstallOutcome.DryRun, dryRun.Outcome);
        Assert.Equal(PackageInstallOutcome.Installed, dryRun.ExpectedOutcome);
        Assert.Equal(Path.Combine(f.StoreRoot, "mcp", PackageId, "1.3.1"), dryRun.Directory);
        Assert.Equal(PackageId, dryRun.Manifest.PackageId);
        Assert.Empty(dryRun.Warnings);
        Assert.Empty(store.List());
        var result = await store.InstallAsync(package, "Test 1.0", "file");
        Assert.Equal(PackageInstallOutcome.Installed, result.Outcome);
        Assert.Null(result.ExpectedOutcome);
        Assert.Equal(Path.Combine(f.StoreRoot, "mcp", PackageId, "1.3.1"), result.Directory);
        Assert.Equal(PackageInstallOutcome.AlreadyInstalled, (await store.InstallAsync(package, "Test 1.0", "file")).Outcome);

        var installed = store.Resolve();
        Assert.Equal(InstalledPackageState.Ok, installed.State);
        Assert.True(installed.IsDefault);
        Assert.Equal("mcp", installed.Record.Kind);
        Assert.Equal(Platform, installed.Record.Platform);
        Assert.Null(installed.Record.Evidence);
        Assert.Equal(Path.Combine(f.StoreRoot, "mcp", PackageId, "1.3.1", "server", "Example.Mcp.Server"), installed.EntryPointPath);
        Assert.Empty(store.Verify(installed));
        Assert.Empty(installed.Manifest.VerifyInstallation(installed.Directory));

        Assert.Equal(["1.3.1"], store.Uninstall(PackageId));
        Assert.Empty(store.List());
        Assert.Empty(store.Uninstall(PackageId));
    }

    [Fact]
    public async Task VerifyInstallation_ChangedAndUnlistedFiles_AreReported()
    {
        using var f = new PackageFixture();
        var build = Build(f.Root);
        var store = Store(f);
        await store.InstallAsync(Pack(f.Root, build, Manifest(build)), null, "file");
        var installed = store.Resolve(PackageId);
        await File.WriteAllTextAsync(Path.Combine(installed.Directory, "server", "Example.Mcp.Server"), "changed");
        await File.WriteAllTextAsync(Path.Combine(installed.Directory, "context", "extra.md"), "extra");
        await File.WriteAllTextAsync(Path.Combine(installed.Directory, "config", "local.json"), "{}");

        var problems = installed.Manifest.VerifyInstallation(installed.Directory);

        Assert.Equal(2, problems.Count);
        Assert.Contains(problems, x => x.Contains("server/Example.Mcp.Server"));
        Assert.Contains(problems, x => x.Contains("context/extra.md"));
        Assert.Equal(3, store.Verify(installed).Count);
    }

    [Fact]
    public async Task Install_SameVersionDifferentContent_IsRejected()
    {
        using var f = new PackageFixture();
        var build = Build(f.Root);
        var store = Store(f);
        await store.InstallAsync(Pack(f.Root, build, Manifest(build)), null, "file");
        await File.WriteAllTextAsync(Path.Combine(build, "context", "about.md"), "# Changed\n");
        var changed = Pack(Path.Combine(f.Root, "second"), build, Manifest(build));

        var exception = await Assert.ThrowsAsync<PackageFormatException>(() => store.InstallAsync(changed, null, "file"));

        Assert.Equal($"Version 1.3.1 of {PackageId} is installed with different content.", exception.Message);
    }

    [Fact]
    public async Task Install_OtherPlatform_IsRejected()
    {
        using var f = new PackageFixture();
        var build = Build(f.Root);
        var package = Pack(f.Root, build, Manifest(build));
        var store = new ServerPackageStore(PackageStore.Open(f.StoreRoot)) { Platform = "win-x64" };

        var exception = await Assert.ThrowsAsync<PackageFormatException>(() => store.InstallAsync(package, null, "file"));

        Assert.Equal($"Package platform {Platform} does not match this machine (win-x64).", exception.Message);
    }

    [Fact]
    public async Task Install_ProfileWithCredential_IsRejected()
    {
        using var f = new PackageFixture();
        var build = Build(f.Root,
            "{ \"schema\": 1, \"name\": \"read-only\", \"description\": \"Read access\", \"serverName\": \"example-server\", " +
            "\"env\": { \"Example__Url\": \"https://admin:Hunter2Secret@example.org/api\" } }");
        var package = Pack(f.Root, build, Manifest(build));

        var exception = await Assert.ThrowsAsync<PackageFormatException>(() => Store(f).InstallAsync(package, null, "file"));

        Assert.DoesNotContain("Hunter2Secret", exception.Message);
        Assert.Equal("config/read-only.json", exception.EntryPath);
    }

    [Fact]
    public async Task Install_UnlistedEntry_IsRejected()
    {
        using var f = new PackageFixture();
        var build = Build(f.Root);
        var manifest = Manifest(build);
        var path = Path.Combine(f.Root, "out", "extra.mcppkg");
        var entries = new List<(string, byte[])> { ("mcp-package.json", manifest.ToBytes()), ("server/extra.dll", [1]) };
        entries.AddRange(manifest.Files.Select(x => (x.Path, File.ReadAllBytes(Path.Combine(build, x.Path)))));
        PackageFixture.WriteZip(path, entries);

        await Assert.ThrowsAsync<PackageFormatException>(() => Store(f).InstallAsync(path, null, "file"));
    }

    [Fact]
    public void Profile_ResolveEnv()
    {
        using var f = new PackageFixture();
        var build = Build(f.Root);

        var profile = ServerProfile.Read(Path.Combine(build, "config", "read-only.json"));
        var env = profile.ResolveEnv("/store", "/store/mcp/x/1.3.1", "<secret>");

        Assert.Equal("example-server", profile.ServerName);
        Assert.Equal("/store", env["Example__Store"]);
        Assert.Equal("/store/mcp/x/1.3.1/context", env["Example__Home"]);
        Assert.Equal("<secret>", env["ExampleApiKey"]);
    }

    [Fact]
    public void Manifest_NewerSchema_IsRejected()
    {
        using var f = new PackageFixture();
        var json = Encoding.UTF8.GetString(Manifest(Build(f.Root)).ToBytes()).Replace("\"schema\": 1", "\"schema\": 2");

        Assert.Throws<PackageFormatException>(() => ServerPackageManifest.Parse(Encoding.UTF8.GetBytes(json)));
    }

    [Fact]
    public void Store_NetworkPath_IsRejected()
    {
        Assert.NotNull(PackageStore.ProblemOfRoot(@"\\server\share\store", rejectNetworkDrive: true));
    }

    [Fact]
    public void ContentHash_CoversPlatformEntryPointAndProfiles()
    {
        using var f = new PackageFixture();
        var build = Build(f.Root);
        var created = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        ServerPackageManifest Create(string platform = Platform, string entryPoint = "server/Example.Mcp.Server",
            string profileName = "read-only", string description = "Read access") =>
            ServerPackageManifest.Create(build, PackageId, "1.3.1", platform, "1.3", entryPoint,
                [new ServerPackageProfile { Name = profileName, File = "config/read-only.json", Description = description }], created);

        var manifest = Create();

        var text = "platform:linux-x64\nentryPoint:server/Example.Mcp.Server\nprofile:read-only:config/read-only.json\n" +
                   string.Concat(manifest.Files.Select(x => $"file:{x.Path}:{x.Sha256}\n"));
        Assert.Equal("sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text))), manifest.ContentHash);
        Assert.NotEqual(manifest.ContentHash, Create(entryPoint: "context/about.md").ContentHash);
        Assert.NotEqual(manifest.ContentHash, Create(platform: "win-x64").ContentHash);
        Assert.NotEqual(manifest.ContentHash, Create(profileName: "reader").ContentHash);
        Assert.Equal(manifest.ContentHash, Create(description: "Other description").ContentHash);
    }

    [Fact]
    public void ContentHash_ChangedEntryPoint_DiffersFromManifest()
    {
        using var f = new PackageFixture();
        var manifest = Manifest(Build(f.Root));
        var json = Encoding.UTF8.GetString(manifest.ToBytes())
            .Replace("\"entryPoint\": \"server/Example.Mcp.Server\"", "\"entryPoint\": \"context/about.md\"");

        var changed = ServerPackageManifest.Parse(Encoding.UTF8.GetBytes(json));

        Assert.Equal(manifest.ContentHash, changed.ContentHash);
        Assert.NotEqual(changed.ContentHash, changed.ComputeContentHash());
    }

    [Theory]
    [InlineData(Damage.Changed, "server/Example.Mcp.Server")]
    [InlineData(Damage.Missing, "server/Example.Mcp.Server")]
    [InlineData(Damage.Extra, "server/extra.dll")]
    public async Task Install_DamagedInstallation_IsRepaired(Damage damage, string file)
    {
        using var f = new PackageFixture();
        var build = Build(f.Root);
        var package = Pack(f.Root, build, Manifest(build));
        var store = Store(f);
        var directory = (await store.InstallAsync(package, null, "file")).Directory;
        await Apply(directory, damage);

        var result = await store.InstallAsync(package, null, "file");

        Assert.Equal(PackageInstallOutcome.Repaired, result.Outcome);
        Assert.Equal(directory, result.Directory);
        Assert.Contains(file, result.Warnings[0]);
        var installed = Assert.Single(store.List());
        Assert.Equal(InstalledPackageState.Ok, installed.State);
        Assert.Empty(store.Verify(installed));
        Assert.Empty(installed.Manifest.VerifyInstallation(installed.Directory));
        Assert.False(Directory.EnumerateFileSystemEntries(Path.Combine(f.StoreRoot, ".trash")).Any());
        Assert.Equal(PackageInstallOutcome.AlreadyInstalled, (await store.InstallAsync(package, null, "file")).Outcome);
    }

    [Fact]
    public async Task Install_Unchanged_WritesNothing()
    {
        using var f = new PackageFixture();
        var build = Build(f.Root);
        var package = Pack(f.Root, build, Manifest(build));
        var store = Store(f);
        var directory = (await store.InstallAsync(package, null, "file")).Directory;
        var record = Path.Combine(directory, "installed.json");
        var bytes = await File.ReadAllBytesAsync(record);
        var written = File.GetLastWriteTimeUtc(record);

        var result = await store.InstallAsync(package, null, "download");

        Assert.Equal(PackageInstallOutcome.AlreadyInstalled, result.Outcome);
        Assert.Empty(result.Warnings);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(record));
        Assert.Equal(written, File.GetLastWriteTimeUtc(record));
    }

    [Fact]
    public async Task Install_DryRunDamaged_ExpectsRepaired()
    {
        using var f = new PackageFixture();
        var build = Build(f.Root);
        var package = Pack(f.Root, build, Manifest(build));
        var store = Store(f);
        var directory = (await store.InstallAsync(package, null, "file")).Directory;
        await Apply(directory, Damage.Changed);

        var result = await store.InstallAsync(package, null, "file", dryRun: true);

        Assert.Equal(PackageInstallOutcome.DryRun, result.Outcome);
        Assert.Equal(PackageInstallOutcome.Repaired, result.ExpectedOutcome);
        Assert.Equal(directory, result.Directory);
        Assert.Contains("server/Example.Mcp.Server", Assert.Single(result.Warnings));
        Assert.Equal("changed", await File.ReadAllTextAsync(Path.Combine(directory, "server", "Example.Mcp.Server")));
    }

    [WindowsFact]
    public async Task Install_RepairWithOpenFile_KeepsPreviousState()
    {
        using var f = new PackageFixture();
        var build = Build(f.Root);
        var package = Pack(f.Root, build, Manifest(build));
        var store = Store(f);
        var directory = (await store.InstallAsync(package, null, "file")).Directory;
        var record = await File.ReadAllBytesAsync(Path.Combine(directory, "installed.json"));
        await Apply(directory, Damage.Changed);

        await using (new FileStream(Path.Combine(directory, "server", "Example.Mcp.Server"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var exception = await Assert.ThrowsAsync<PackageStoreException>(() => store.InstallAsync(package, null, "file"));
            Assert.Contains("in use", exception.Message);
        }

        Assert.Equal("changed", await File.ReadAllTextAsync(Path.Combine(directory, "server", "Example.Mcp.Server")));
        Assert.Equal(record, await File.ReadAllBytesAsync(Path.Combine(directory, "installed.json")));
        Assert.Single(store.Verify(Assert.Single(store.List())));
        Assert.Equal(PackageInstallOutcome.Repaired, (await store.InstallAsync(package, null, "file")).Outcome);
    }

    public enum Damage
    {
        Changed,
        Missing,
        Extra
    }

    private static async Task Apply(string directory, Damage damage)
    {
        var program = Path.Combine(directory, "server", "Example.Mcp.Server");
        switch (damage)
        {
            case Damage.Changed:
                // same size, other content
                await File.WriteAllTextAsync(program, "changed");
                break;
            case Damage.Missing:
                File.Delete(program);
                break;
            case Damage.Extra:
                await File.WriteAllTextAsync(Path.Combine(directory, "server", "extra.dll"), "extra");
                break;
        }
    }
}
