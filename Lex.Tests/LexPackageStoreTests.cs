using System.Text.Json;
using PayrollEngine.Lex.Packaging;
using Xunit;

namespace PayrollEngine.Lex.Tests;

public class LexPackageStoreTests
{
    [Fact]
    public async Task Install_NewVersion_IsInstalled()
    {
        using var f = await PackageFixture.Create();
        var package = (await f.PackSucceeded()).PackagePath;
        var store = f.Store();

        var result = await store.InstallAsync(package, "Test 1.0", "file");

        Assert.Equal(PackageInstallOutcome.Installed, result.Outcome);
        Assert.Equal(Path.Combine(f.StoreRoot, "lex", PackageFixture.PackageId, "2026.1"), result.Directory);
        var installed = Assert.Single(store.List());
        Assert.Equal(InstalledPackageState.Ok, installed.State);
        Assert.True(installed.IsDefault);
        Assert.Equal("lex", installed.Record.Kind);
        Assert.Equal("snapshot", installed.Record.Evidence);
        Assert.Equal("file", installed.Record.Source);
        Assert.Equal("Test 1.0", installed.Record.Tool);
        Assert.Equal(Path.GetFileName(package), installed.Record.PackageFile);
        Assert.Equal(result.Manifest.ContentHash, installed.Record.ContentHash);
        Assert.Empty(store.Verify(installed, includeEvidence: true));
        Assert.True(File.Exists(Path.Combine(result.Directory, "satellites", "Data.Tax.2026", "files", PackageFixture.ContentFileName)));
        Assert.False(Directory.EnumerateFileSystemEntries(Path.Combine(f.StoreRoot, ".staging")).Any());
    }

    [Fact]
    public async Task Install_SameVersionSameContent_IsAlreadyInstalled()
    {
        using var f = await PackageFixture.Create();
        var package = (await f.PackSucceeded()).PackagePath;
        var store = f.Store();
        await store.InstallAsync(package, null, "file");
        var before = Assert.Single(store.List()).Record.Installed;

        var result = await store.InstallAsync(package, null, "download");

        Assert.Equal(PackageInstallOutcome.AlreadyInstalled, result.Outcome);
        var installed = Assert.Single(store.List());
        Assert.Equal(before, installed.Record.Installed);
        Assert.Equal("file", installed.Record.Source);
    }

    [Fact]
    public async Task Install_SameVersionDifferentContent_IsRejected()
    {
        using var f = await PackageFixture.Create();
        var first = (await f.PackSucceeded(Path.Combine(f.Root, "out1"))).PackagePath;
        await f.AddSatellite(rate: "9.5");
        var second = (await f.PackSucceeded(Path.Combine(f.Root, "out2"))).PackagePath;
        var store = f.Store();
        await store.InstallAsync(first, null, "file");

        var exception = await Assert.ThrowsAsync<PackageFormatException>(() => store.InstallAsync(second, null, "file"));

        Assert.Equal($"Version 2026.1 of {PackageFixture.PackageId} is installed with different content.", exception.Message);
        Assert.Equal(InstalledPackageState.Ok, Assert.Single(store.List()).State);
        await Assert.ThrowsAsync<PackageFormatException>(() => store.InstallAsync(second, null, "file", dryRun: true));
    }

    [Fact]
    public async Task Install_LevelChange_IsReplaced()
    {
        using var f = await PackageFixture.Create();
        var snapshotLevel = (await f.PackSucceeded(Path.Combine(f.Root, "out1"))).PackagePath;
        var evidenceLevel = (await f.PackSucceeded(Path.Combine(f.Root, "out2"), LexEvidenceLevel.Evidence)).PackagePath;
        var store = f.Store();
        await store.InstallAsync(snapshotLevel, null, "file");

        var result = await store.InstallAsync(evidenceLevel, null, "file");

        Assert.Equal(PackageInstallOutcome.Replaced, result.Outcome);
        var installed = Assert.Single(store.List());
        Assert.Equal("evidence", installed.Record.Evidence);
        Assert.Equal(LexEvidenceLevel.Evidence, installed.Manifest.Evidence);
        Assert.True(File.Exists(Path.Combine(installed.Directory, "satellites", "Data.Tax.2026", "files", PackageFixture.EvidenceFileName)));
        Assert.Empty(store.Verify(installed, includeEvidence: true));
        Assert.False(Directory.EnumerateFileSystemEntries(Path.Combine(f.StoreRoot, ".trash")).Any());

        var back = await store.InstallAsync(snapshotLevel, null, "file");
        Assert.Equal(PackageInstallOutcome.Replaced, back.Outcome);
        Assert.False(File.Exists(Path.Combine(installed.Directory, "satellites", "Data.Tax.2026", "files", PackageFixture.EvidenceFileName)));
    }

    [Fact]
    public async Task Install_Aborted_LeavesStoreUnchanged()
    {
        using var f = await PackageFixture.Create();
        var package = (await f.PackSucceeded()).PackagePath;
        var store = f.Store();
        store.BeforeCommit = _ => throw new IOException("aborted");

        await Assert.ThrowsAsync<IOException>(() => store.InstallAsync(package, null, "file"));

        Assert.Empty(store.List());
        Assert.False(Directory.Exists(Path.Combine(f.StoreRoot, "lex", PackageFixture.PackageId)));
        Assert.False(Directory.EnumerateFileSystemEntries(Path.Combine(f.StoreRoot, ".staging")).Any());

        store.BeforeCommit = null;
        var result = await store.InstallAsync(package, null, "file");
        Assert.Equal(PackageInstallOutcome.Installed, result.Outcome);
    }

    [Fact]
    public async Task Install_AbortedReplace_KeepsPreviousVersion()
    {
        using var f = await PackageFixture.Create();
        var snapshotLevel = (await f.PackSucceeded(Path.Combine(f.Root, "out1"))).PackagePath;
        var evidenceLevel = (await f.PackSucceeded(Path.Combine(f.Root, "out2"), LexEvidenceLevel.Evidence)).PackagePath;
        var store = f.Store();
        await store.InstallAsync(snapshotLevel, null, "file");
        store.BeforeCommit = _ => throw new OperationCanceledException();

        await Assert.ThrowsAsync<OperationCanceledException>(() => store.InstallAsync(evidenceLevel, null, "file"));

        var installed = Assert.Single(store.List());
        Assert.Equal("snapshot", installed.Record.Evidence);
        Assert.Empty(store.Verify(installed, includeEvidence: true));
    }

    [Fact]
    public async Task Install_LeftoverStagingFolder_IsRemoved()
    {
        using var f = await PackageFixture.Create();
        var package = (await f.PackSucceeded()).PackagePath;
        var leftover = Path.Combine(f.StoreRoot, ".staging", "leftover");
        Directory.CreateDirectory(leftover);
        await File.WriteAllTextAsync(Path.Combine(leftover, "file.txt"), "x");

        await f.Store().InstallAsync(package, null, "file");

        Assert.False(Directory.Exists(leftover));
    }

    [Fact]
    public async Task Install_DryRun_ChangesNothing()
    {
        using var f = await PackageFixture.Create();
        var package = (await f.PackSucceeded()).PackagePath;
        var store = f.Store();

        var result = await store.InstallAsync(package, null, "file", dryRun: true);

        Assert.Equal(PackageInstallOutcome.DryRun, result.Outcome);
        Assert.Equal(PackageInstallOutcome.Installed, result.ExpectedOutcome);
        Assert.Empty(store.List());
        Assert.False(Directory.Exists(f.StoreRoot));
    }

    [Fact]
    public async Task Install_StoreLocked_IsRejected()
    {
        using var f = await PackageFixture.Create();
        var package = (await f.PackSucceeded()).PackagePath;
        var packageStore = PackageStore.Open(f.StoreRoot);
        packageStore.LockTimeout = TimeSpan.FromMilliseconds(300);
        var store = new LexPackageStore(packageStore);

        using (packageStore.AcquireLock(CancellationToken.None))
        {
            await Assert.ThrowsAsync<PackageStoreException>(() => store.InstallAsync(package, null, "file"));
        }
    }

    [Fact]
    public async Task Install_UnknownSource_IsRejected()
    {
        using var f = await PackageFixture.Create();
        var package = (await f.PackSucceeded()).PackagePath;

        await Assert.ThrowsAsync<ArgumentException>(() => f.Store().InstallAsync(package, null, "https://example.org/x"));
    }

    [Fact]
    public async Task Uninstall_NotInstalled_ReturnsEmpty()
    {
        using var f = await PackageFixture.Create();

        Assert.Empty(f.Store().Uninstall(PackageFixture.PackageId));
        Assert.Empty(f.Store().Uninstall(PackageFixture.PackageId, "2026.1"));
    }

    [Fact]
    public async Task Uninstall_Installed_RemovesVersion()
    {
        using var f = await PackageFixture.Create();
        var package = (await f.PackSucceeded()).PackagePath;
        var store = f.Store();
        await store.InstallAsync(package, null, "file");

        var removed = store.Uninstall(PackageFixture.PackageId.ToUpperInvariant(), "2026.1.0");

        Assert.Equal(["2026.1"], removed);
        Assert.Empty(store.List());
        Assert.False(Directory.Exists(Path.Combine(f.StoreRoot, "lex", PackageFixture.PackageId)));
        Assert.False(Directory.EnumerateFileSystemEntries(Path.Combine(f.StoreRoot, ".trash")).Any());
    }

    [Fact]
    public async Task List_DefaultVersion_IsHighestRelease()
    {
        using var f = await PackageFixture.Create();
        var store = f.Store();
        foreach (var version in new[] { "2026.1", "2026.2-beta.1", "2025.3" })
        {
            f.WriteDeclaration(version);
            await store.InstallAsync((await f.PackSucceeded()).PackagePath, null, "file");
        }

        var list = store.List();

        Assert.Equal(["2025.3", "2026.1", "2026.2-beta.1"], list.Select(x => x.Version));
        Assert.Equal("2026.1", Assert.Single(list, x => x.IsDefault).Version);
        Assert.Equal("2026.1", store.Resolve(PackageFixture.PackageId).Version);
        Assert.Equal("2026.1", store.Resolve(PackageFixture.PackageId, "2026.1.0").Version);
        Assert.Equal("2026.2-beta.1", store.Resolve(PackageFixture.PackageId, "2026.2-BETA.1").Version);
        Assert.Null(store.Resolve(PackageFixture.PackageId, "2027.1"));
        Assert.Null(store.Resolve("Example.Other"));
    }

    [Fact]
    public async Task List_PrereleaseOnly_IsDefault()
    {
        using var f = await PackageFixture.Create();
        var store = f.Store();
        f.WriteDeclaration("2026.1-beta.2");
        await store.InstallAsync((await f.PackSucceeded()).PackagePath, null, "file");

        Assert.Equal("2026.1-beta.2", store.Resolve(PackageFixture.PackageId).Version);
    }

    [Fact]
    public async Task List_States_AreDerived()
    {
        using var f = await PackageFixture.Create();
        var store = f.Store();
        var directory = (await store.InstallAsync((await f.PackSucceeded()).PackagePath, null, "file")).Directory;
        var lexDirectory = Path.Combine(f.StoreRoot, "lex", PackageFixture.PackageId);
        Directory.CreateDirectory(Path.Combine(lexDirectory, "2026.9"));
        Directory.CreateDirectory(Path.Combine(lexDirectory, ".hidden"));
        Directory.CreateDirectory(Path.Combine(f.StoreRoot, "lex", ".staging-like"));

        var list = store.List();

        Assert.Equal(2, list.Count);
        Assert.Equal(InstalledPackageState.Incomplete, Assert.Single(list, x => x.Version == "2026.9").State);

        await File.WriteAllTextAsync(Path.Combine(directory, "lex-package.json"), "{ broken");
        Assert.Equal(InstalledPackageState.Unreadable, store.Resolve(PackageFixture.PackageId, "2026.1").State);
        Assert.Null(store.Resolve(PackageFixture.PackageId));
    }

    [Fact]
    public async Task List_ChangedContentHash_IsDamaged()
    {
        using var f = await PackageFixture.Create();
        var store = f.Store();
        var result = await store.InstallAsync((await f.PackSucceeded()).PackagePath, null, "file");
        var manifestPath = Path.Combine(result.Directory, "lex-package.json");
        var text = await File.ReadAllTextAsync(manifestPath);
        await File.WriteAllTextAsync(manifestPath, text.Replace(result.Manifest.Satellites[0].Snapshot.Sha256, new string('0', 64)));

        var installed = Assert.Single(store.List());

        Assert.Equal(InstalledPackageState.Damaged, installed.State);
        Assert.NotNull(installed.Reason);
    }

    [Fact]
    public async Task Verify_ChangedOrUnlistedFile_IsReported()
    {
        using var f = await PackageFixture.Create();
        var store = f.Store();
        var result = await store.InstallAsync((await f.PackSucceeded()).PackagePath, null, "file");
        var filesDirectory = Path.Combine(result.Directory, "satellites", "Data.Tax.2026", "files");
        await File.WriteAllTextAsync(Path.Combine(filesDirectory, PackageFixture.ContentFileName), "{ \"A\": 1.1, \"B\": 8.5 }");
        await File.WriteAllTextAsync(Path.Combine(filesDirectory, "extra.txt"), "x");

        var installed = Assert.Single(store.List());
        var problems = store.Verify(installed, includeEvidence: false);

        Assert.Equal(InstalledPackageState.Ok, installed.State);
        Assert.Contains(problems, x => x.Contains(PackageFixture.ContentFileName));
        Assert.Contains(problems, x => x.Contains("extra.txt"));
    }

    [Fact]
    public async Task InstalledRecord_HasNoPath()
    {
        using var f = await PackageFixture.Create();
        var store = f.Store();
        var result = await store.InstallAsync((await f.PackSucceeded()).PackagePath, null, "download");

        using var document = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(result.Directory, "installed.json")));
        var root = document.RootElement;

        Assert.Equal(1, root.GetProperty("schema").GetInt32());
        Assert.Equal("Example.Regulation.XX.Lex.2026.1.lexpkg", root.GetProperty("packageFile").GetString());
        Assert.Equal("download", root.GetProperty("source").GetString());
        Assert.False(root.TryGetProperty("platform", out _));
    }

    [Theory]
    [InlineData(@"\\server\share\store")]
    [InlineData("//server/share/store")]
    [InlineData(@"\\?\C:\store")]
    [InlineData("relative/store")]
    public void Open_NotPermittedStore_IsRejected(string root)
    {
        Assert.NotNull(PackageStore.ProblemOfRoot(root, rejectNetworkDrive: false));
        var exception = Assert.Throws<PackageStoreException>(() => PackageStore.Open(root));
        Assert.StartsWith($"Package store '{root}' is not permitted: ", exception.Message);
    }

    [Fact]
    public void DefaultRoot_IsBelowLocalApplicationData()
    {
        var root = PackageStore.DefaultRoot();

        Assert.EndsWith(Path.Combine("PayrollEngine", "packages"), root);
        Assert.Null(PackageStore.ProblemOfRoot(root, rejectNetworkDrive: false));
    }

    [Theory]
    [InlineData(ServerPackageTests.Damage.Changed, PackageFixture.ContentFileName)]
    [InlineData(ServerPackageTests.Damage.Missing, PackageFixture.ContentFileName)]
    [InlineData(ServerPackageTests.Damage.Extra, "extra.txt")]
    public async Task Install_DamagedInstallation_IsRepaired(ServerPackageTests.Damage damage, string file)
    {
        using var f = await PackageFixture.Create();
        var package = (await f.PackSucceeded()).PackagePath;
        var store = f.Store();
        var directory = (await store.InstallAsync(package, null, "file")).Directory;
        await Apply(directory, damage);

        var result = await store.InstallAsync(package, null, "file");

        Assert.Equal(PackageInstallOutcome.Repaired, result.Outcome);
        Assert.Equal(directory, result.Directory);
        Assert.Contains(file, result.Warnings[0]);
        var installed = Assert.Single(store.List());
        Assert.Equal(InstalledPackageState.Ok, installed.State);
        Assert.Empty(store.Verify(installed, includeEvidence: true));
        Assert.False(Directory.EnumerateFileSystemEntries(Path.Combine(f.StoreRoot, ".trash")).Any());
        Assert.Equal(PackageInstallOutcome.AlreadyInstalled, (await store.InstallAsync(package, null, "file")).Outcome);
    }

    [Fact]
    public async Task Install_ChangedEvidenceDocument_IsRepaired()
    {
        using var f = await PackageFixture.Create();
        var package = (await f.PackSucceeded(evidence: LexEvidenceLevel.Evidence)).PackagePath;
        var store = f.Store();
        var directory = (await store.InstallAsync(package, null, "file")).Directory;
        await File.WriteAllBytesAsync(Path.Combine(FilesDirectory(directory), PackageFixture.EvidenceFileName), [4, 3, 2, 1]);

        var result = await store.InstallAsync(package, null, "file");

        Assert.Equal(PackageInstallOutcome.Repaired, result.Outcome);
        Assert.Contains(PackageFixture.EvidenceFileName, result.Warnings[0]);
        Assert.Empty(store.Verify(Assert.Single(store.List()), includeEvidence: true));
    }

    [Fact]
    public async Task Install_Unchanged_WritesNothing()
    {
        using var f = await PackageFixture.Create();
        var package = (await f.PackSucceeded()).PackagePath;
        var store = f.Store();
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
        using var f = await PackageFixture.Create();
        var package = (await f.PackSucceeded()).PackagePath;
        var store = f.Store();
        var directory = (await store.InstallAsync(package, null, "file")).Directory;
        await Apply(directory, ServerPackageTests.Damage.Changed);
        var record = await File.ReadAllBytesAsync(Path.Combine(directory, "installed.json"));

        var result = await store.InstallAsync(package, null, "file", dryRun: true);

        Assert.Equal(PackageInstallOutcome.DryRun, result.Outcome);
        Assert.Equal(PackageInstallOutcome.Repaired, result.ExpectedOutcome);
        Assert.Equal(directory, result.Directory);
        Assert.Contains(PackageFixture.ContentFileName, Assert.Single(result.Warnings));
        Assert.Equal(record, await File.ReadAllBytesAsync(Path.Combine(directory, "installed.json")));
        Assert.NotEmpty(store.Verify(Assert.Single(store.List()), includeEvidence: false));
    }

    [WindowsFact]
    public async Task Install_RepairWithOpenFile_KeepsPreviousState()
    {
        using var f = await PackageFixture.Create();
        var package = (await f.PackSucceeded()).PackagePath;
        var store = f.Store();
        var directory = (await store.InstallAsync(package, null, "file")).Directory;
        var record = await File.ReadAllBytesAsync(Path.Combine(directory, "installed.json"));
        await Apply(directory, ServerPackageTests.Damage.Changed);
        var content = Path.Combine(FilesDirectory(directory), PackageFixture.ContentFileName);

        await using (new FileStream(content, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var exception = await Assert.ThrowsAsync<PackageStoreException>(() => store.InstallAsync(package, null, "file"));
            Assert.Contains("in use", exception.Message);
        }

        Assert.Equal(ChangedContent, await File.ReadAllTextAsync(content));
        Assert.Equal(record, await File.ReadAllBytesAsync(Path.Combine(directory, "installed.json")));
        Assert.NotEmpty(store.Verify(Assert.Single(store.List()), includeEvidence: false));
        Assert.Equal(PackageInstallOutcome.Repaired, (await store.InstallAsync(package, null, "file")).Outcome);
    }

    [Fact]
    public async Task Install_FailedCommitOfRepair_RestoresPreviousVersion()
    {
        using var f = await PackageFixture.Create();
        var package = (await f.PackSucceeded()).PackagePath;
        var store = f.Store();
        var directory = (await store.InstallAsync(package, null, "file")).Directory;
        await Apply(directory, ServerPackageTests.Damage.Changed);
        // the staging folder vanishes, so the second rename fails after the first
        store.BeforeCommit = staging => Directory.Delete(staging, recursive: true);

        await Assert.ThrowsAsync<PackageStoreException>(() => store.InstallAsync(package, null, "file"));

        Assert.Equal(ChangedContent, await File.ReadAllTextAsync(Path.Combine(FilesDirectory(directory), PackageFixture.ContentFileName)));
        Assert.Equal(InstalledPackageState.Ok, Assert.Single(store.List()).State);
        store.BeforeCommit = null;
        Assert.Equal(PackageInstallOutcome.Repaired, (await store.InstallAsync(package, null, "file")).Outcome);
    }

    [Fact]
    public async Task Install_AbortBetweenRenames_InstallsAgain()
    {
        using var f = await PackageFixture.Create();
        var package = (await f.PackSucceeded()).PackagePath;
        var store = f.Store();
        var directory = (await store.InstallAsync(package, null, "file")).Directory;
        // state after the old version was moved to the trash and the process ended
        Directory.CreateDirectory(Path.Combine(f.StoreRoot, ".trash"));
        Directory.Move(directory, Path.Combine(f.StoreRoot, ".trash", "aborted"));
        Directory.CreateDirectory(Path.Combine(f.StoreRoot, ".staging", "aborted"));

        Assert.Empty(store.List());
        var result = await store.InstallAsync(package, null, "file");

        Assert.Equal(PackageInstallOutcome.Installed, result.Outcome);
        Assert.Empty(store.Verify(Assert.Single(store.List()), includeEvidence: true));
        Assert.False(Directory.EnumerateFileSystemEntries(Path.Combine(f.StoreRoot, ".trash")).Any());
        Assert.False(Directory.EnumerateFileSystemEntries(Path.Combine(f.StoreRoot, ".staging")).Any());
    }

    [Fact]
    public async Task Install_UnreadableRecord_IsRejected()
    {
        using var f = await PackageFixture.Create();
        var package = (await f.PackSucceeded()).PackagePath;
        var store = f.Store();
        var directory = (await store.InstallAsync(package, null, "file")).Directory;
        await File.WriteAllTextAsync(Path.Combine(directory, "installed.json"), "{ broken");

        var exception = await Assert.ThrowsAsync<PackageFormatException>(() => store.InstallAsync(package, null, "file"));

        Assert.Contains("uninstall it first", exception.Message);
        Assert.Equal("{ broken", await File.ReadAllTextAsync(Path.Combine(directory, "installed.json")));
    }

    [Fact]
    public async Task Uninstall_StoreLocked_IsRejected()
    {
        using var f = await PackageFixture.Create();
        var package = (await f.PackSucceeded()).PackagePath;
        var packageStore = PackageStore.Open(f.StoreRoot);
        packageStore.LockTimeout = TimeSpan.FromMilliseconds(300);
        var store = new LexPackageStore(packageStore);
        await store.InstallAsync(package, null, "file");

        using (packageStore.AcquireLock(CancellationToken.None))
        {
            Assert.Throws<PackageStoreException>(() => store.Uninstall(PackageFixture.PackageId));
        }

        Assert.Equal(InstalledPackageState.Ok, Assert.Single(store.List()).State);
        Assert.Equal(["2026.1"], store.Uninstall(PackageFixture.PackageId));
    }

    private const string ChangedContent = "{ \"A\": 7.6, \"B\": 8.5 }";

    private static string FilesDirectory(string directory) =>
        Path.Combine(directory, "satellites", "Data.Tax.2026", "files");

    private static async Task Apply(string directory, ServerPackageTests.Damage damage)
    {
        var content = Path.Combine(FilesDirectory(directory), PackageFixture.ContentFileName);
        switch (damage)
        {
            case ServerPackageTests.Damage.Changed:
                // same size, other content
                await File.WriteAllTextAsync(content, ChangedContent);
                break;
            case ServerPackageTests.Damage.Missing:
                File.Delete(content);
                break;
            case ServerPackageTests.Damage.Extra:
                await File.WriteAllTextAsync(Path.Combine(FilesDirectory(directory), "extra.txt"), "x");
                break;
        }
    }

    [SymbolicLinkFact]
    public async Task List_LinkedVersionFolder_IsDamaged()
    {
        using var f = await PackageFixture.Create();
        var store = f.Store();
        var result = await store.InstallAsync((await f.PackSucceeded()).PackagePath, null, "file");
        var copy = Path.Combine(f.Root, "copy");
        Directory.Move(result.Directory, copy);
        Directory.CreateSymbolicLink(result.Directory, copy);

        var installed = Assert.Single(store.List());

        Assert.Equal(InstalledPackageState.Damaged, installed.State);
    }
}
