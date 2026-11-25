using System.IO.Compression;
using System.Text;
using PayrollEngine.Lex.Packaging;
using Xunit;

namespace PayrollEngine.Lex.Tests;

public class LexPackageTests
{
    private const string ContentPath = "satellites/Data.Tax.2026/files/" + PackageFixture.ContentFileName;
    private const string EvidencePath = "satellites/Data.Tax.2026/files/" + PackageFixture.EvidenceFileName;

    [Fact]
    public async Task Pack_SameState_SameBytes()
    {
        using var f = await PackageFixture.Create();

        var first = await f.PackSucceeded(Path.Combine(f.Root, "out1"));
        var second = await f.PackSucceeded(Path.Combine(f.Root, "out2"));

        Assert.Equal(await File.ReadAllBytesAsync(first.PackagePath), await File.ReadAllBytesAsync(second.PackagePath));
        Assert.Equal(first.PackageSha256, second.PackageSha256);
        Assert.Equal("Example.Regulation.XX.Lex.2026.1.lexpkg", Path.GetFileName(first.PackagePath));
    }

    [Fact]
    public async Task Pack_WritesManifestAndArchive()
    {
        using var f = await PackageFixture.Create();

        var result = await f.PackSucceeded();

        var manifest = result.Manifest;
        Assert.Equal(PackageFixture.PackageId, manifest.PackageId);
        Assert.Equal("2026.1", manifest.Version);
        Assert.Equal(LexEvidenceLevel.Snapshot, manifest.Evidence);
        Assert.Equal("Example.Regulation.XX", manifest.Regulation.PackageId);
        Assert.Equal("XX.Regulation", manifest.Regulation.Name);
        var satellite = Assert.Single(manifest.Satellites);
        Assert.Equal("Data.Tax.2026", satellite.Name);
        Assert.Equal("XX", satellite.Authority);
        Assert.Equal("Data.Tax", satellite.Regulation);
        var file = Assert.Single(satellite.Files);
        Assert.Equal(ContentPath, file.Path);
        Assert.Equal(LexFileKind.Content, file.Kind);
        Assert.Empty(satellite.OmittedFiles);
        Assert.Equal(manifest.ComputeContentHash(), manifest.ContentHash);
        Assert.Equal("LICENSE.txt", Assert.Single(manifest.PackageFiles).Path);

        using var archive = LexPackageArchive.Open(result.PackagePath);
        Assert.Empty(archive.Verify());
        Assert.Equal(result.PackageSha256, archive.Sha256);
        Assert.Equal(f.ReadSnapshotSourceHash(), archive.ReadSnapshot("Data.Tax.2026").SourceHash);
        var lookup = Assert.Single(Assert.Single(archive.ReadIndex("Data.Tax.2026").Regulations).Lookups);
        Assert.Equal("TaxRates", lookup.Name);
        Assert.Equal(["A", "B"], lookup.Keys);
        Assert.Throws<ArgumentException>(() => archive.ReadSnapshot("Data.Other"));
    }

    [Fact]
    public async Task Pack_ChangedContentFile_IsRejected()
    {
        using var f = await PackageFixture.Create();
        await File.WriteAllTextAsync(Path.Combine(f.LexDirectory(), PackageFixture.ContentFileName), "{ \"A\": 9.9 }");

        var result = await f.Pack();

        Assert.False(result.Succeeded);
        Assert.Contains(result.Findings, x => x.Rule == LexPackRule.SnapshotStale);
        Assert.False(File.Exists(result.PackagePath));
    }

    [Fact]
    public async Task Pack_MissingContentFile_IsRejected()
    {
        using var f = await PackageFixture.Create();
        File.Delete(Path.Combine(f.LexDirectory(), PackageFixture.ContentFileName));

        var result = await f.Pack();

        Assert.Contains(result.Findings, x => x.Rule == LexPackRule.FileMissing && x.Subject == PackageFixture.ContentFileName);
    }

    [Fact]
    public async Task Pack_MissingEvidenceWithoutOmittedFiles_IsRejected()
    {
        using var f = await PackageFixture.Create(evidence: "evidence");
        File.Delete(Path.Combine(f.LexDirectory(), PackageFixture.EvidenceFileName));

        var result = await f.Pack();

        Assert.Contains(result.Findings, x => x.Rule == LexPackRule.FileMissing && x.Subject == PackageFixture.EvidenceFileName);
    }

    [Fact]
    public async Task Pack_MissingEvidenceWithOmittedFiles_IsPacked()
    {
        using var f = await PackageFixture.Create();
        f.WriteDeclaration(evidence: "evidence",
            omittedFiles: "[ { \"satellite\": \"Data.Tax.2026\", \"fileName\": \"guide.pdf\", \"reason\": \"Licensed document\" } ]");
        File.Delete(Path.Combine(f.LexDirectory(), PackageFixture.EvidenceFileName));

        var result = await f.PackSucceeded();

        var satellite = Assert.Single(result.Manifest.Satellites);
        Assert.DoesNotContain(satellite.Files, x => x.Kind == LexFileKind.Evidence);
        var omitted = Assert.Single(satellite.OmittedFiles);
        Assert.Equal(PackageFixture.EvidenceFileName, omitted.FileName);
        Assert.Equal("Licensed document", omitted.Reason);
        using var archive = LexPackageArchive.Open(result.PackagePath);
        Assert.Empty(archive.Verify());
    }

    [Fact]
    public async Task Pack_MissingEvidenceAtSnapshotLevel_IsPacked()
    {
        using var f = await PackageFixture.Create();
        File.Delete(Path.Combine(f.LexDirectory(), PackageFixture.EvidenceFileName));

        var result = await f.PackSucceeded();

        Assert.Empty(Assert.Single(result.Manifest.Satellites).OmittedFiles);
    }

    [Fact]
    public async Task Pack_OmittedFilesAtSnapshotLevel_IsNotice()
    {
        using var f = await PackageFixture.Create();
        f.WriteDeclaration(omittedFiles: "[ { \"satellite\": \"Data.Tax.2026\", \"fileName\": \"guide.pdf\", \"reason\": \"Licensed\" } ]");

        var result = await f.PackSucceeded();

        Assert.Single(result.Notices);
        Assert.Empty(Assert.Single(result.Manifest.Satellites).OmittedFiles);
    }

    [Fact]
    public async Task Pack_EvidenceLevel_PacksEvidence()
    {
        using var f = await PackageFixture.Create(evidence: "evidence");

        var result = await f.PackSucceeded();

        var satellite = Assert.Single(result.Manifest.Satellites);
        Assert.Contains(satellite.Files, x => x.Path == EvidencePath && x.Kind == LexFileKind.Evidence);
    }

    [Fact]
    public async Task Pack_LevelChange_KeepsContentHash()
    {
        using var f = await PackageFixture.Create();

        var snapshot = await f.PackSucceeded(Path.Combine(f.Root, "out1"));
        var evidence = await f.PackSucceeded(Path.Combine(f.Root, "out2"), LexEvidenceLevel.Evidence);

        Assert.Equal(snapshot.Manifest.ContentHash, evidence.Manifest.ContentHash);
        Assert.NotEqual(snapshot.PackageSha256, evidence.PackageSha256);
    }

    [Fact]
    public async Task Pack_ExistingPackageFile_IsRejected()
    {
        using var f = await PackageFixture.Create();
        await f.PackSucceeded();

        var result = await f.Pack();

        Assert.Contains(result.Findings, x => x.Rule == LexPackRule.VersionExists);
    }

    [Fact]
    public async Task Pack_UnknownDeclarationProperty_IsRejected()
    {
        using var f = await PackageFixture.Create();
        await File.WriteAllTextAsync(f.DeclarationPath, (await File.ReadAllTextAsync(f.DeclarationPath))
            .Replace("\"schema\": 1,", "\"schema\": 1, \"target\": \"x\","));

        var result = await f.Pack();

        Assert.Contains(result.Findings, x => x.Rule == LexPackRule.Declaration && x.Message.Contains("target"));
    }

    [Fact]
    public async Task Pack_DeclarationWithBackslashPaths_IsNormalized()
    {
        using var f = await PackageFixture.Create();
        Directory.CreateDirectory(Path.Combine(f.BaseDirectory, "legal"));
        await File.WriteAllTextAsync(Path.Combine(f.BaseDirectory, "legal", "LICENSE.txt"), "License\n");
        await File.WriteAllTextAsync(f.DeclarationPath, (await File.ReadAllTextAsync(f.DeclarationPath))
            .Replace("\"license\": \"LICENSE.txt\"", "\"license\": \"legal\\\\LICENSE.txt\", \"satelliteRoot\": \"..\\\\\""));

        var declaration = LexPackageDeclaration.Read(f.DeclarationPath);
        var result = await f.PackSucceeded();

        Assert.Equal("legal/LICENSE.txt", declaration.License);
        Assert.Equal("../", declaration.SatelliteRoot);
        Assert.Equal("LICENSE.txt", Assert.Single(result.Manifest.PackageFiles).Path);
    }

    [Fact]
    public async Task Pack_AbsoluteDeclarationPath_IsRejected()
    {
        using var f = await PackageFixture.Create();
        await File.WriteAllTextAsync(f.DeclarationPath, (await File.ReadAllTextAsync(f.DeclarationPath))
            .Replace("\"license\": \"LICENSE.txt\"", "\"license\": \"/etc/LICENSE.txt\""));

        var result = await f.Pack();

        Assert.Contains(result.Findings, x => x.Rule == LexPackRule.Declaration && x.Message.Contains("relative path expected"));
    }

    [Fact]
    public async Task Pack_Credential_IsRejectedWithoutValue()
    {
        using var f = new PackageFixture();
        await f.AddSatellite(quote: "see password=Hunter2Secret in the guide");
        f.WriteDeclaration();

        var result = await f.Pack();

        var finding = Assert.Single(result.Findings, x => x.Rule == LexPackRule.Credential);
        Assert.DoesNotContain("Hunter2Secret", finding.Message);
        Assert.DoesNotContain("Hunter2Secret", finding.Subject ?? string.Empty);
    }

    [Fact]
    public async Task Pack_NoCredential_HasNoFinding()
    {
        using var f = new PackageFixture();
        await f.AddSatellite(quote: "The tax rate is 7.5 per cent, see the password policy section");
        f.WriteDeclaration();

        var result = await f.Pack();

        Assert.DoesNotContain(result.Findings, x => x.Rule == LexPackRule.Credential);
    }

    [Fact]
    public async Task Pack_PackageLimit_IsRejected()
    {
        using var f = await PackageFixture.Create();

        var result = await LexPackageBuilder.PackAsync(new LexPackOptions
        {
            DeclarationPath = f.DeclarationPath,
            OutputDirectory = f.OutputDirectory,
            Limits = new PackageLimits
            {
                MaxPackageBytes = PackageLimits.Lex.MaxPackageBytes, MaxEntries = PackageLimits.Lex.MaxEntries,
                MaxEntryBytes = 10, MaxTotalBytes = PackageLimits.Lex.MaxTotalBytes,
                MaxManifestBytes = PackageLimits.Lex.MaxManifestBytes, MaxPathLength = 200, MaxSegmentLength = 128
            }
        });

        Assert.Contains(result.Findings, x => x.Rule == LexPackRule.Limit);
    }

    [Fact]
    public async Task Pack_TwoSatellites_InDeclarationOrder()
    {
        using var f = new PackageFixture();
        // ReSharper disable once RedundantArgumentDefaultValue
        await f.AddSatellite("Data.Tax.2026");
        await f.AddSatellite("Data.Tax.2025", "2025-01-01");
        f.WriteDeclaration(satellites: ["Data.Tax.2026", "Data.Tax.2025"]);

        var result = await f.PackSucceeded();

        Assert.Equal(["Data.Tax.2026", "Data.Tax.2025"], result.Manifest.Satellites.Select(x => x.Name));
    }

    [Theory]
    [InlineData("satellites/../evil.txt")]
    [InlineData("/etc/evil.txt")]
    [InlineData("C:/evil.txt")]
    [InlineData("satellites\\evil.txt")]
    public async Task Open_InvalidEntryPath_IsRejected(string entryName)
    {
        using var f = await PackageFixture.Create();
        var package = (await f.PackSucceeded()).PackagePath;
        var target = PackageFixture.Rewrite(package, Path.Combine(f.Root, "bad", "bad.lexpkg"), (name, bytes) => (name, bytes),
            [(entryName, "x"u8.ToArray())]);

        var exception = Assert.Throws<PackageFormatException>(() => LexPackageArchive.Open(target));
        Assert.Equal(entryName, exception.EntryPath);
    }

    [Fact]
    public async Task Open_LinkEntry_IsRejected()
    {
        using var f = await PackageFixture.Create();
        var package = (await f.PackSucceeded()).PackagePath;
        var entries = new List<(string Name, byte[] Bytes)>();
        // ReSharper disable once MethodHasAsyncOverload
        // ReSharper disable once UseAwaitUsing
        using (var archive = ZipFile.OpenRead(package))
        {
            foreach (var entry in archive.Entries)
            {
                // ReSharper disable once MethodHasAsyncOverload
                // ReSharper disable once UseAwaitUsing
                using var stream = entry.Open();
                using var buffer = new MemoryStream();
                await stream.CopyToAsync(buffer);
                entries.Add((entry.FullName, buffer.ToArray()));
            }
        }
        var target = Path.Combine(f.Root, "bad", "link.lexpkg");
        PackageFixture.WriteZip(target, entries, entry =>
        {
            if (entry.FullName == ContentPath)
            {
                entry.ExternalAttributes = unchecked((int)0xA1FF0000);
            }
        });

        var exception = Assert.Throws<PackageFormatException>(() => LexPackageArchive.Open(target));
        Assert.Contains("link", exception.Message);
    }

    [Fact]
    public async Task Open_UnlistedEntry_IsRejected()
    {
        using var f = await PackageFixture.Create();
        var package = (await f.PackSucceeded()).PackagePath;
        var target = PackageFixture.Rewrite(package, Path.Combine(f.Root, "bad", "extra.lexpkg"), (name, bytes) => (name, bytes),
            [("satellites/Data.Tax.2026/files/extra.txt", "x"u8.ToArray())]);

        Assert.Throws<PackageFormatException>(() => LexPackageArchive.Open(target));
    }

    [Fact]
    public async Task Open_ReservedEntry_IsIgnored()
    {
        using var f = await PackageFixture.Create();
        var package = (await f.PackSucceeded()).PackagePath;
        var target = PackageFixture.Rewrite(package, Path.Combine(f.Root, "ok", "reserved.lexpkg"), (name, bytes) => (name, bytes),
            [("distribution.json", "{}"u8.ToArray())]);

        using var archive = LexPackageArchive.Open(target);
        Assert.Empty(archive.Verify());
    }

    [Fact]
    public async Task Open_ChangedFile_IsReportedByVerify()
    {
        using var f = await PackageFixture.Create();
        var package = (await f.PackSucceeded()).PackagePath;
        var target = PackageFixture.Rewrite(package, Path.Combine(f.Root, "bad", "changed.lexpkg"),
            (name, bytes) => name == ContentPath ? (name, bytes.Select(x => x == (byte)'7' ? (byte)'8' : x).ToArray()) : (name, bytes));

        using var archive = LexPackageArchive.Open(target);
        Assert.Contains(archive.Verify(), x => x.Contains(PackageFixture.ContentFileName));
    }

    [Fact]
    public async Task Open_SizeLimit_IsRejected()
    {
        using var f = await PackageFixture.Create();
        var package = (await f.PackSucceeded()).PackagePath;
        var limits = new PackageLimits
        {
            MaxPackageBytes = 100, MaxEntries = 100, MaxEntryBytes = 1000, MaxTotalBytes = 1000, MaxManifestBytes = 100000,
            MaxPathLength = 200, MaxSegmentLength = 128
        };

        Assert.Throws<PackageFormatException>(() => LexPackageArchive.Open(package, limits));
    }

    [Fact]
    public async Task Open_EntryLimit_IsRejected()
    {
        using var f = await PackageFixture.Create();
        var package = (await f.PackSucceeded()).PackagePath;
        var limits = new PackageLimits
        {
            MaxPackageBytes = PackageLimits.Lex.MaxPackageBytes, MaxEntries = 2, MaxEntryBytes = PackageLimits.Lex.MaxEntryBytes,
            MaxTotalBytes = PackageLimits.Lex.MaxTotalBytes, MaxManifestBytes = PackageLimits.Lex.MaxManifestBytes,
            MaxPathLength = 200, MaxSegmentLength = 128
        };

        Assert.Throws<PackageFormatException>(() => LexPackageArchive.Open(package, limits));
    }

    [Fact]
    public async Task Manifest_BackslashPath_IsRejected()
    {
        using var f = await PackageFixture.Create();
        var manifest = (await f.PackSucceeded()).Manifest;
        var json = Encoding.UTF8.GetString(manifest.ToBytes())
            .Replace(ContentPath, ContentPath.Replace("/", "\\\\"));

        Assert.Throws<PackageFormatException>(() => LexPackageManifest.Parse(Encoding.UTF8.GetBytes(json)));
    }

    [Fact]
    public async Task Manifest_NewerSchema_IsRejected()
    {
        using var f = await PackageFixture.Create();
        var manifest = (await f.PackSucceeded()).Manifest;
        var json = Encoding.UTF8.GetString(manifest.ToBytes()).Replace("\"schema\": 1", "\"schema\": 2");

        var exception = Assert.Throws<PackageFormatException>(() => LexPackageManifest.Parse(Encoding.UTF8.GetBytes(json)));
        Assert.Contains("newer package format", exception.Message);
    }

    [Fact]
    public async Task Manifest_UnknownProperty_IsIgnored()
    {
        using var f = await PackageFixture.Create();
        var manifest = (await f.PackSucceeded()).Manifest;
        var json = Encoding.UTF8.GetString(manifest.ToBytes()).Replace("\"schema\": 1,", "\"schema\": 1, \"future\": true,");

        var parsed = LexPackageManifest.Parse(Encoding.UTF8.GetBytes(json));

        Assert.Equal(manifest.ContentHash, parsed.ContentHash);
    }

    [Fact]
    public async Task Manifest_SameAuthorityRegulationValidFrom_IsRejected()
    {
        using var f = new PackageFixture();
        // ReSharper disable once RedundantArgumentDefaultValue
        await f.AddSatellite("Data.Tax.2026");
        await f.AddSatellite("Data.Tax.2025", "2025-01-01");
        f.WriteDeclaration(satellites: ["Data.Tax.2026", "Data.Tax.2025"]);
        var manifest = (await f.PackSucceeded()).Manifest;
        var json = Encoding.UTF8.GetString(manifest.ToBytes())
            .Replace("\"validFrom\": \"2025-01-01\"", "\"validFrom\": \"2026-01-01\"");

        var exception = Assert.Throws<PackageFormatException>(() => LexPackageManifest.Parse(Encoding.UTF8.GetBytes(json)));

        Assert.Contains("Data.Tax.2026, Data.Tax.2025 have the same authority, regulation and validFrom", exception.Message);
        Assert.NotNull(LexPackageManifest.Parse(manifest.ToBytes()));
    }

    [SymbolicLinkFact]
    public async Task Pack_LinkedContentFile_IsRejected()
    {
        using var f = await PackageFixture.Create();
        var content = Path.Combine(f.LexDirectory(), PackageFixture.ContentFileName);
        var target = Path.Combine(f.Root, "outside.json");
        File.Move(content, target);
        File.CreateSymbolicLink(content, target);

        var result = await f.Pack();

        Assert.False(result.Succeeded);
        Assert.Contains(result.Findings, x => x.Rule == LexPackRule.Path && x.Subject == PackageFixture.ContentFileName);
        Assert.False(File.Exists(result.PackagePath));
    }

    [SymbolicLinkFact]
    public async Task Pack_LinkedLexFolder_IsRejected()
    {
        using var f = await PackageFixture.Create();
        var target = Path.Combine(f.Root, "outside-lex");
        Directory.Move(f.LexDirectory(), target);
        Directory.CreateSymbolicLink(f.LexDirectory(), target);

        var result = await f.Pack();

        Assert.False(result.Succeeded);
        Assert.Contains(result.Findings, x => x.Rule == LexPackRule.Path && x.Subject == ".lex");
    }

    [SymbolicLinkFact]
    public async Task Pack_LinkedLicenseFile_IsRejected()
    {
        using var f = await PackageFixture.Create();
        var license = Path.Combine(f.BaseDirectory, "LICENSE.txt");
        var target = Path.Combine(f.Root, "LICENSE-outside.txt");
        File.Move(license, target);
        File.CreateSymbolicLink(license, target);

        var result = await f.Pack();

        Assert.False(result.Succeeded);
        Assert.Contains(result.Findings, x => x.Rule == LexPackRule.Path && x.Subject == "LICENSE.txt");
    }

    [Fact]
    public void DeclarationSchema_IsEmbedded()
    {
        Assert.Contains("https://payrollengine.org/schemas/lex-package/v1.json", LexPackageDeclaration.SchemaJson);
    }
}
