using PayrollEngine.Lex.Packaging;
using Xunit;

namespace PayrollEngine.Lex.Tests;

public class LexPackageDiffTests
{
    private static async Task<string> PackVersion(PackageFixture f, string version, string folder,
        LexEvidenceLevel? evidence = null, params string[] satellites)
    {
        f.WriteDeclaration(version, satellites: satellites);
        return (await f.PackSucceeded(Path.Combine(f.Root, folder), evidence)).PackagePath;
    }

    private static LexPackageDiff Diff(string packageA, string packageB, string satellite = null)
    {
        using var a = LexPackageArchive.Open(packageA);
        using var b = LexPackageArchive.Open(packageB);
        return LexPackageDiff.Compare(a, b, satellite);
    }

    [Fact]
    public async Task Compare_SamePackages_NoDifference()
    {
        using var f = await PackageFixture.Create();
        var first = await PackVersion(f, "2026.1", "out1");
        var second = await PackVersion(f, "2026.2", "out2");

        var diff = Diff(first, second);

        Assert.Equal(PackageFixture.PackageId, diff.PackageId);
        Assert.Equal("2026.1", diff.VersionA);
        Assert.Equal("2026.2", diff.VersionB);
        var satellite = Assert.Single(diff.Satellites);
        Assert.Equal("Data.Tax.2026", satellite.Name);
        Assert.Equal(LexDiffKind.Unchanged, satellite.Kind);
        Assert.Equal(satellite.SourceHashA, satellite.SourceHashB);
        Assert.Empty(satellite.Entries);
        Assert.Empty(satellite.Sources);
        Assert.Empty(satellite.Index);
    }

    [Fact]
    public async Task Compare_NewEntry_IsAdded()
    {
        using var f = await PackageFixture.Create();
        var first = await PackVersion(f, "2026.1", "out1");
        await f.AddSatellite(extraEntry: true);
        var second = await PackVersion(f, "2026.2", "out2");

        var satellite = Assert.Single(Diff(first, second).Satellites);

        Assert.Equal(LexDiffKind.Changed, satellite.Kind);
        var entry = Assert.Single(satellite.Entries);
        Assert.Equal("TaxRates.B", entry.Key);
        Assert.Equal(LexDiffKind.Added, entry.Kind);
        Assert.Null(entry.ContentA);
        Assert.Equal("2", entry.ContentB);
        Assert.Empty(entry.Fields);
        Assert.Empty(satellite.Sources);
        Assert.Empty(satellite.Index);
    }

    [Fact]
    public async Task Compare_DroppedEntry_IsRemoved()
    {
        using var f = await PackageFixture.Create();
        await f.AddSatellite(extraEntry: true);
        var first = await PackVersion(f, "2026.1", "out1");
        await f.AddSatellite();
        var second = await PackVersion(f, "2026.2", "out2");

        var satellite = Assert.Single(Diff(first, second).Satellites);

        Assert.Equal(LexDiffKind.Changed, satellite.Kind);
        var entry = Assert.Single(satellite.Entries);
        Assert.Equal("TaxRates.B", entry.Key);
        Assert.Equal(LexDiffKind.Removed, entry.Kind);
        Assert.Equal("2", entry.ContentA);
        Assert.Null(entry.ContentB);
    }

    [Fact]
    public async Task Compare_ChangedContent_NamesTheFields()
    {
        using var f = await PackageFixture.Create();
        var first = await PackVersion(f, "2026.1", "out1");
        await f.AddSatellite(rate: "9.5");
        var second = await PackVersion(f, "2026.2", "out2");

        var satellite = Assert.Single(Diff(first, second).Satellites);

        Assert.Equal(LexDiffKind.Changed, satellite.Kind);
        Assert.NotEqual(satellite.SourceHashA, satellite.SourceHashB);
        Assert.Equal(2, satellite.Entries.Count);
        var inline = satellite.Entries[0];
        Assert.Equal("TaxRates.A", inline.Key);
        Assert.Equal(LexDiffKind.Changed, inline.Kind);
        Assert.Equal(["content"], inline.Fields);
        Assert.Equal("7.5", inline.ContentA);
        Assert.Equal("9.5", inline.ContentB);
        var file = satellite.Entries[1];
        Assert.Equal("TaxRates.All", file.Key);
        Assert.Equal(["contentFile"], file.Fields);
        Assert.Null(file.ContentA);
        Assert.Null(file.ContentB);
    }

    [Theory]
    [InlineData("sourceQuote")]
    [InlineData("unit")]
    public async Task Compare_ChangedField_IsNamed(string field)
    {
        using var f = await PackageFixture.Create();
        var first = await PackVersion(f, "2026.1", "out1");
        if (field == "sourceQuote")
        {
            await f.AddSatellite(quote: "The rate is 7.5.");
        }
        else
        {
            await f.AddSatellite(unit: "%");
        }
        var second = await PackVersion(f, "2026.2", "out2");

        var satellite = Assert.Single(Diff(first, second).Satellites);

        var entry = Assert.Single(satellite.Entries);
        Assert.Equal("TaxRates.A", entry.Key);
        Assert.Equal([field], entry.Fields);
    }

    [Fact]
    public async Task Compare_ChangedSource_IsListed()
    {
        using var f = await PackageFixture.Create();
        var first = await PackVersion(f, "2026.1", "out1");
        await f.AddSatellite(sourceDescription: "Tax guide, second edition");
        var second = await PackVersion(f, "2026.2", "out2");

        var satellite = Assert.Single(Diff(first, second).Satellites);

        Assert.Equal(LexDiffKind.Changed, satellite.Kind);
        var source = Assert.Single(satellite.Sources);
        Assert.Equal("https://example.org/tax-guide", source.Url);
        Assert.Equal(LexDiffKind.Changed, source.Kind);
        Assert.Empty(satellite.Entries);
        Assert.Empty(satellite.Index);
    }

    [Fact]
    public async Task Compare_ChangedIndex_IsListed_WithoutContentChange()
    {
        using var f = await PackageFixture.Create();
        var first = await PackVersion(f, "2026.1", "out1");
        await f.AddSatellite(indexKey: "C");
        var second = await PackVersion(f, "2026.2", "out2");

        var satellite = Assert.Single(Diff(first, second).Satellites);

        Assert.Equal(LexDiffKind.Changed, satellite.Kind);
        Assert.Equal(satellite.SourceHashA, satellite.SourceHashB);
        Assert.Empty(satellite.Entries);
        Assert.Empty(satellite.Sources);
        var index = Assert.Single(satellite.Index);
        Assert.Equal("TaxRates", index.Lookup);
        Assert.Equal("C", index.Key);
        Assert.Equal(LexDiffKind.Added, index.Kind);

        var reverse = Assert.Single(Diff(second, first).Satellites);
        Assert.Equal(LexDiffKind.Removed, Assert.Single(reverse.Index).Kind);
    }

    [Fact]
    public async Task Compare_SatelliteInOneVersionOnly_IsAddedOrRemoved()
    {
        using var f = await PackageFixture.Create();
        var first = await PackVersion(f, "2026.1", "out1");
        await f.AddSatellite("Data.Tax.2025", "2025-01-01");
        var second = await PackVersion(f, "2026.2", "out2", satellites: ["Data.Tax.2026", "Data.Tax.2025"]);

        var added = Diff(first, second);

        Assert.Equal(["Data.Tax.2025", "Data.Tax.2026"], added.Satellites.Select(x => x.Name));
        var satellite = added.Satellites[0];
        Assert.Equal(LexDiffKind.Added, satellite.Kind);
        Assert.Null(satellite.SourceHashA);
        Assert.NotNull(satellite.SourceHashB);
        Assert.Equal(["TaxRates.A", "TaxRates.All"], satellite.Entries.Select(x => x.Key));
        Assert.All(satellite.Entries, x => Assert.Equal(LexDiffKind.Added, x.Kind));
        Assert.Equal(LexDiffKind.Added, Assert.Single(satellite.Sources).Kind);
        Assert.Equal(LexDiffKind.Unchanged, added.Satellites[1].Kind);

        var removed = Diff(second, first);
        Assert.Equal(LexDiffKind.Removed, removed.Satellites[0].Kind);
        Assert.Null(removed.Satellites[0].SourceHashB);
        Assert.All(removed.Satellites[0].Entries, x => Assert.Equal(LexDiffKind.Removed, x.Kind));

        var filtered = Diff(first, second, "data.tax.2025");
        Assert.Equal("Data.Tax.2025", Assert.Single(filtered.Satellites).Name);
        var other = Diff(first, second, "Data.Tax.2026");
        Assert.Equal(LexDiffKind.Unchanged, Assert.Single(other.Satellites).Kind);
    }

    [Fact]
    public async Task Compare_UnknownSatellite_Throws()
    {
        using var f = await PackageFixture.Create();
        var first = await PackVersion(f, "2026.1", "out1");
        var second = await PackVersion(f, "2026.2", "out2");

        var exception = Assert.Throws<ArgumentException>(() => Diff(first, second, "Data.Tax.1999"));

        Assert.Contains("Unknown satellite 'Data.Tax.1999', available: Data.Tax.2026.", exception.Message);
    }

    [Fact]
    public async Task Compare_IsSortedAndDeterministic()
    {
        using var f = await PackageFixture.Create();
        await f.AddSatellite("Data.Tax.2025", "2025-01-01");
        var first = await PackVersion(f, "2026.1", "out1", satellites: ["Data.Tax.2026", "Data.Tax.2025"]);
        await f.AddSatellite(rate: "9.5", extraEntry: true, indexKey: "C", sourceDescription: "Second edition");
        var second = await PackVersion(f, "2026.2", "out2", satellites: ["Data.Tax.2026", "Data.Tax.2025"]);

        var diff = Diff(first, second);
        var again = Diff(first, second);

        Assert.Equal(["Data.Tax.2025", "Data.Tax.2026"], diff.Satellites.Select(x => x.Name));
        var satellite = diff.Satellites[1];
        Assert.Equal(["TaxRates.A", "TaxRates.All", "TaxRates.B"], satellite.Entries.Select(x => x.Key));
        Assert.Equal(LexDiffKind.Changed, satellite.Sources.Single().Kind);
        Assert.Equal("C", satellite.Index.Single().Key);
        Assert.Equal(Summary(diff), Summary(again));
    }

    [Fact]
    public async Task Compare_EvidenceLevelChange_IsNoDifference()
    {
        using var f = await PackageFixture.Create();
        var snapshotLevel = await PackVersion(f, "2026.1", "out1");
        var evidenceLevel = await PackVersion(f, "2026.1", "out2", LexEvidenceLevel.Evidence);

        var diff = Diff(snapshotLevel, evidenceLevel);

        var satellite = Assert.Single(diff.Satellites);
        Assert.Equal(LexDiffKind.Unchanged, satellite.Kind);
        Assert.Empty(satellite.Entries);
        Assert.Empty(satellite.Sources);
        Assert.Empty(satellite.Index);
    }

    [Fact]
    public async Task Compare_InstalledVersions_EqualsPackageFiles()
    {
        using var f = await PackageFixture.Create();
        var first = await PackVersion(f, "2026.1", "out1");
        await f.AddSatellite(rate: "9.5", extraEntry: true);
        var second = await PackVersion(f, "2026.2", "out2");
        var store = f.Store();
        await store.InstallAsync(first, null, "file");
        await store.InstallAsync(second, null, "file");

        var installed = LexPackageDiff.Compare(store.Resolve(PackageFixture.PackageId, "2026.1")!,
            store.Resolve(PackageFixture.PackageId, "2026.2")!);

        Assert.Equal(Summary(Diff(first, second)), Summary(installed));
        Assert.Equal("2026.1", installed.VersionA);
        Assert.Equal("2026.2", installed.VersionB);
    }

    [Fact]
    public async Task Compare_InstalledVersionNotUsable_Throws()
    {
        using var f = await PackageFixture.Create();
        var first = await PackVersion(f, "2026.1", "out1");
        var second = await PackVersion(f, "2026.2", "out2");
        var store = f.Store();
        await store.InstallAsync(first, null, "file");
        await store.InstallAsync(second, null, "file");
        File.Delete(Path.Combine(f.StoreRoot, "lex", PackageFixture.PackageId, "2026.2", "installed.json"));

        var a = store.Resolve(PackageFixture.PackageId, "2026.1")!;
        var b = store.Resolve(PackageFixture.PackageId, "2026.2")!;

        Assert.Throws<PackageFormatException>(() => LexPackageDiff.Compare(a, b));
    }

    [Fact]
    public async Task Compare_InstalledFileChanged_Throws()
    {
        using var f = await PackageFixture.Create();
        var first = await PackVersion(f, "2026.1", "out1");
        var second = await PackVersion(f, "2026.2", "out2");
        var store = f.Store();
        await store.InstallAsync(first, null, "file");
        await store.InstallAsync(second, null, "file");
        var snapshot = Path.Combine(f.StoreRoot, "lex", PackageFixture.PackageId, "2026.2", "satellites", "Data.Tax.2026", "snapshot.json");
        await File.AppendAllTextAsync(snapshot, " ");

        var a = store.Resolve(PackageFixture.PackageId, "2026.1")!;
        var b = store.Resolve(PackageFixture.PackageId, "2026.2")!;

        Assert.Throws<PackageFormatException>(() => LexPackageDiff.Compare(a, b));
    }

    /// <summary>All values of a comparison as one text, for equality checks</summary>
    private static string Summary(LexPackageDiff diff) =>
        string.Join("\n", diff.Satellites.Select(x =>
            $"{x.Name}|{x.Kind}|{x.SourceHashA}|{x.SourceHashB}|" +
            string.Join(";", x.Entries.Select(e => $"{e.Key},{e.Kind},{string.Join("+", e.Fields)},{e.ContentA},{e.ContentB}")) + "|" +
            string.Join(";", x.Sources.Select(s => $"{s.Url},{s.Kind}")) + "|" +
            string.Join(";", x.Index.Select(i => $"{i.Lookup},{i.Key},{i.Kind}"))));
}
