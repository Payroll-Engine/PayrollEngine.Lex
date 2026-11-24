using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using PayrollEngine.Lex.Packaging;
using Xunit;

namespace PayrollEngine.Lex.Tests;

/// <summary>
/// Temporary repository layout for lex packages: a base folder with regulation-package.json and the declaration
/// lex-package.json, and data satellites next to it (Data.Tax.2026, optionally Data.Tax.2025), each with a
/// Regulation folder, regulation-package.json, lex.json, a content file, an evidence document and a snapshot.
/// A package store below the same temporary root.
/// </summary>
internal sealed class PackageFixture : IDisposable
{
    internal const string PackageId = "Example.Regulation.XX.Lex";
    internal const string ContentFileName = "rates.json";
    internal const string EvidenceFileName = "guide.pdf";

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    // ReSharper disable once StringLiteralTypo
    internal string Root { get; } = Path.Combine(Path.GetTempPath(), "lexpkgtest-" + Guid.NewGuid().ToString("N"));
    internal string BaseDirectory => Path.Combine(Root, "Example.Regulation.XX");
    internal string DeclarationPath => Path.Combine(BaseDirectory, "lex-package.json");
    internal string StoreRoot => Path.Combine(Root, "store");
    internal string OutputDirectory => Path.Combine(Root, "out");

    internal string SatelliteDirectory(string satellite = "Data.Tax.2026") => Path.Combine(Root, satellite);
    internal string LexDirectory(string satellite = "Data.Tax.2026") => Path.Combine(SatelliteDirectory(satellite), ".lex");

    internal PackageFixture()
    {
        Directory.CreateDirectory(BaseDirectory);
        File.WriteAllText(Path.Combine(BaseDirectory, "regulation-package.json"),
            "{ \"packageId\": \"Example.Regulation.XX\", \"regulationName\": \"XX.Regulation\" }");
        File.WriteAllText(Path.Combine(BaseDirectory, "LICENSE.txt"), "MIT License\n");
    }

    /// <summary>Create a satellite with snapshot</summary>
    internal async Task AddSatellite(string satellite = "Data.Tax.2026", string validFrom = "2026-01-01", string rate = "7.5",
        string quote = null, bool extraEntry = false, string sourceDescription = "Tax guide", string indexKey = null,
        string unit = null)
    {
        var directory = SatelliteDirectory(satellite);
        Directory.CreateDirectory(Path.Combine(directory, "Regulation"));
        Directory.CreateDirectory(LexDirectory(satellite));
        await File.WriteAllTextAsync(Path.Combine(directory, "regulation-package.json"),
            $"{{ \"packageId\": \"Example.{satellite}\", \"regulationName\": \"{satellite}\" }}");
        await File.WriteAllTextAsync(Path.Combine(directory, "Regulation", "Tax.json"),
            "{ \"tenants\": [ { \"regulations\": [ { \"name\": \"" + satellite + "\", \"namespace\": \"XX\", \"validFrom\": \"" +
            validFrom + "T00:00:00Z\", \"lookups\": [ { \"name\": \"TaxRates\", \"values\": [ " +
            "{ \"key\": \"A\", \"value\": \"1\" }, { \"key\": \"B\", \"value\": \"2\" }" +
            (indexKey != null ? ", { \"key\": \"" + indexKey + "\", \"value\": \"3\" }" : string.Empty) + " ] } ] } ] } ] }");
        await File.WriteAllTextAsync(Path.Combine(LexDirectory(satellite), ContentFileName), "{ \"A\": " + rate + ", \"B\": 8.5 }");
        File.WriteAllBytes(Path.Combine(LexDirectory(satellite), EvidenceFileName), [1, 2, 3, 4]);
        var manifest = new Manifest
        {
            Authority = "XX",
            Regulation = "Data.Tax",
            ValidFrom = validFrom,
            Provider = "Example Tax Authority",
            Sources = [new Source { Url = "https://example.org/tax-guide", Description = sourceDescription }],
            Values =
            [
                new Entry
                {
                    Key = "TaxRates.A", Content = rate, SourceUrls = ["https://example.org/tax-guide"], SourceLocation = "p. 1",
                    LegalReference = "Tax Act s. 1", SourceQuote = quote, Unit = unit,
                    Verification = new Verification { Mode = Verification.ModeAuto, VerifiedOn = "2026-01-10", Method = "Test 1.0" }
                },
                new Entry
                {
                    Key = "TaxRates.All", ContentFile = ContentFileName, SourceUrls = ["https://example.org/tax-guide"],
                    SourceLocation = "p. 2", LegalReference = "Tax Act s. 2"
                },
                ..extraEntry
                    ? [new Entry { Key = "TaxRates.B", Content = "2", SourceUrls = ["https://example.org/tax-guide"], SourceLocation = "p. 3" }]
                    : Array.Empty<Entry>()
            ],
            Files = [new EvidenceFile { FileName = EvidenceFileName }]
        };
        await File.WriteAllTextAsync(Path.Combine(LexDirectory(satellite), "lex.json"), JsonSerializer.Serialize(manifest, WriteOptions));
        File.Delete(Path.Combine(LexDirectory(satellite), "snapshot.json"));
        var result = await SnapshotOperation.RunAsync(Path.Combine(LexDirectory(satellite), "lex.json"));
        Assert.Equal(SnapshotStatus.Created, result.Status);
    }

    /// <summary>Write the declaration</summary>
    internal void WriteDeclaration(string version = "2026.1", string evidence = null, string omittedFiles = null,
        params string[] satellites)
    {
        satellites = satellites.Length == 0 ? ["Data.Tax.2026"] : satellites;
        var json = "{\n  \"schema\": 1,\n  \"packageId\": \"" + PackageId + "\",\n  \"version\": \"" + version + "\",\n" +
                   "  \"satellites\": [ " + string.Join(", ", satellites.Select(x => "\"" + x + "\"")) + " ],\n" +
                   (evidence != null ? "  \"evidence\": \"" + evidence + "\",\n" : string.Empty) +
                   (omittedFiles != null ? "  \"omittedFiles\": " + omittedFiles + ",\n" : string.Empty) +
                   "  \"license\": \"LICENSE.txt\"\n}\n";
        File.WriteAllText(DeclarationPath, json);
    }

    /// <summary>Default fixture: one satellite and a declaration</summary>
    internal static async Task<PackageFixture> Create(string evidence = null)
    {
        var fixture = new PackageFixture();
        await fixture.AddSatellite();
        fixture.WriteDeclaration(evidence: evidence);
        return fixture;
    }

    /// <summary>Pack into an output folder</summary>
    internal Task<LexPackResult> Pack(string outputDirectory = null, LexEvidenceLevel? evidence = null) =>
        LexPackageBuilder.PackAsync(new LexPackOptions
        {
            DeclarationPath = DeclarationPath,
            OutputDirectory = outputDirectory ?? OutputDirectory,
            Evidence = evidence,
            Tool = "Test 1.0"
        });

    /// <summary>Pack and assert success</summary>
    internal async Task<LexPackResult> PackSucceeded(string outputDirectory = null, LexEvidenceLevel? evidence = null)
    {
        var result = await Pack(outputDirectory, evidence);
        Assert.True(result.Succeeded, string.Join("; ", result.Findings.Select(x => $"{x.Rule}: {x.Message}")));
        return result;
    }

    internal LexPackageStore Store() => new(PackageStore.Open(StoreRoot));

    /// <summary>Source hash of the snapshot in the repository</summary>
    internal string ReadSnapshotSourceHash(string satellite = "Data.Tax.2026") =>
        JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(Path.Combine(LexDirectory(satellite), "snapshot.json")),
            LexJson.SnapshotOptions)!.SourceHash;

    /// <summary>Rewrite a package archive: each entry passes through <paramref name="change"/> (null removes it)</summary>
    internal static string Rewrite(string packagePath, string targetPath,
        Func<string, byte[], (string Name, byte[] Bytes)?> change, IEnumerable<(string Name, byte[] Bytes)> add = null)
    {
        var entries = new List<(string Name, byte[] Bytes)>();
        using (var archive = ZipFile.OpenRead(packagePath))
        {
            foreach (var entry in archive.Entries)
            {
                using var stream = entry.Open();
                using var buffer = new MemoryStream();
                stream.CopyTo(buffer);
                var changed = change(entry.FullName, buffer.ToArray());
                if (changed != null)
                {
                    entries.Add(changed.Value);
                }
            }
        }
        entries.AddRange(add ?? []);
        WriteZip(targetPath, entries);
        return targetPath;
    }

    /// <summary>Write a zip file with the given entries</summary>
    internal static void WriteZip(string path, IEnumerable<(string Name, byte[] Bytes)> entries, Action<ZipArchiveEntry> configure = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var stream = new FileStream(path, FileMode.Create);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create);
        foreach (var (name, bytes) in entries)
        {
            var entry = archive.CreateEntry(name);
            configure?.Invoke(entry);
            using var target = entry.Open();
            target.Write(bytes);
        }
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // best effort
        }
    }
}
