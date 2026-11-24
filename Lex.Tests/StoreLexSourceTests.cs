using PayrollEngine.Lex.Packaging;
using Xunit;

namespace PayrollEngine.Lex.Tests;

public class StoreLexSourceTests
{
    private const string ManifestId = PackageFixture.PackageId + "@2026.1/XX/Data.Tax/2026-01-01";

    private static async Task<(PackageFixture Fixture, LexPackageStore Store, LexInstallResult Result)> Install()
    {
        var f = await PackageFixture.Create();
        var store = f.Store();
        var result = await store.InstallAsync((await f.PackSucceeded()).PackagePath, null, "file");
        return (f, store, result);
    }

    [Fact]
    public async Task List_ReturnsSatellites()
    {
        var (f, store, result) = await Install();
        using (f)
        {
            var source = new StoreLexSource(store);

            var info = Assert.Single(await source.ListManifestsAsync());

            Assert.Equal(ManifestId, info.Id);
            Assert.Equal("Data.Tax.2026", info.Satellite);
            Assert.Equal("XX", info.Authority);
            Assert.Equal("Data.Tax", info.Regulation);
            Assert.Equal("2026-01-01", info.ValidFrom);
            Assert.Equal(2, info.Entries);
            Assert.Equal(1, info.AutoVerified);
            Assert.Equal(1, info.Files);
            Assert.Equal(LexSnapshotState.Current, info.SnapshotState);
            Assert.Equal(result.Manifest.ContentHash, info.ContentHash);
            Assert.Null(info.Error);
            Assert.Equal(InstalledPackageState.Ok, Assert.Single(source.Packages).State);
        }
    }

    [Fact]
    public async Task Entries_UseSnapshot()
    {
        var (f, store, _) = await Install();
        using (f)
        {
            var source = new StoreLexSource(store);

            var entries = await source.GetEntriesAsync(ManifestId.ToLowerInvariant());
            var entry = await source.GetEntryAsync(ManifestId, "TaxRates.A");

            Assert.Equal(["TaxRates.A", "TaxRates.All"], entries.Select(x => x.Key));
            Assert.Equal("7.5", entry.Entry.Content);
            Assert.Equal("https://example.org/tax-guide", Assert.Single(entry.Sources).Url);
            Assert.Equal(LexEntrySnapshotState.Current, entry.SnapshotState);
            Assert.Equal(f.ReadSnapshotSourceHash(), source.SourceHash(ManifestId));
            Assert.Equal("TaxRates", Assert.Single(Assert.Single(source.Index(ManifestId).Regulations).Lookups).Name);
            Assert.Null(await source.GetManifestAsync("unknown"));
            Assert.Null(await source.GetEntriesAsync("unknown"));
            Assert.Null(source.SourceHash("unknown"));
        }
    }

    [Fact]
    public async Task DamagedPackage_IsListedWithError()
    {
        var (f, store, result) = await Install();
        using (f)
        {
            await File.WriteAllTextAsync(
                Path.Combine(result.Directory, "satellites", "Data.Tax.2026", "files", PackageFixture.ContentFileName), "{}");

            var source = new StoreLexSource(store);

            var info = Assert.Single(await source.ListManifestsAsync());
            Assert.NotNull(info.Error);
            Assert.Equal(InstalledPackageState.Damaged, Assert.Single(source.Packages).State);
            Assert.Null(await source.GetManifestAsync(ManifestId));
        }
    }

    [Fact]
    public async Task WithoutVerify_ChangedContentFile_IsLoaded()
    {
        var (f, store, result) = await Install();
        using (f)
        {
            await File.WriteAllTextAsync(
                Path.Combine(result.Directory, "satellites", "Data.Tax.2026", "files", PackageFixture.ContentFileName), "{}");

            var source = new StoreLexSource(store, verifyOnLoad: false);

            Assert.NotNull(await source.GetManifestAsync(ManifestId));
        }
    }

    [Fact]
    public async Task EmptyStore_IsEmpty()
    {
        using var f = new PackageFixture();

        var source = new StoreLexSource(f.Store());

        Assert.Empty(await source.ListManifestsAsync());
        Assert.Empty(source.Packages);
    }
}
