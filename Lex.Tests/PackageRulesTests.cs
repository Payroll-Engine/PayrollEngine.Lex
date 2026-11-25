using PayrollEngine.Lex.Packaging;
using Xunit;

namespace PayrollEngine.Lex.Tests;

public class PackageRulesTests
{
    [Theory]
    [InlineData("2026.1", "2026.1.0", 0)]
    [InlineData("2026.1", "2026.2", -1)]
    [InlineData("2026.10", "2026.9", 1)]
    [InlineData("2026.1-beta.1", "2026.1", -1)]
    [InlineData("2026.1-beta.2", "2026.1-beta.10", -1)]
    [InlineData("2026.1-alpha", "2026.1-beta", -1)]
    [InlineData("2026.1-BETA.1", "2026.1-beta.1", 0)]
    [InlineData("1.3.1", "1.3.1.0", 0)]
    public void Version_Order(string a, string b, int expected)
    {
        Assert.Equal(expected, Math.Sign(PackageVersion.Parse(a).CompareTo(PackageVersion.Parse(b))));
    }

    [Theory]
    [InlineData("2026")]
    [InlineData("2026.1.2.3.4")]
    [InlineData("v2026.1")]
    [InlineData("2026.1-")]
    [InlineData("2026.1-beta..1")]
    [InlineData("")]
    public void Version_Invalid(string text)
    {
        Assert.False(PackageVersion.TryParse(text, out _));
    }

    [Fact]
    public void Version_Prerelease()
    {
        Assert.True(PackageVersion.Parse("2026.1-rc.1").IsPrerelease);
        Assert.False(PackageVersion.Parse("2026.1").IsPrerelease);
        Assert.Equal("2026.1-rc.1", PackageVersion.Parse("2026.1-rc.1").ToString());
    }

    [Theory]
    [InlineData("Example.Regulation.XX.Lex", true)]
    [InlineData("Example_Server-1", true)]
    [InlineData("", false)]
    [InlineData("Example Lex", false)]
    [InlineData("../Example", false)]
    public void PackageId_IsValid(string packageId, bool expected)
    {
        Assert.Equal(expected, PackageId.IsValid(packageId));
    }

    [Theory]
    [InlineData("satellites/Data.Tax.2026/files/rates.json", true)]
    [InlineData("LICENSE.txt", true)]
    [InlineData("satellites\\Data.Tax.2026", false)]
    [InlineData("../evil.txt", false)]
    [InlineData("satellites/./x", false)]
    [InlineData("/etc/evil.txt", false)]
    [InlineData("C:/evil.txt", false)]
    [InlineData("satellites//x", false)]
    [InlineData("satellites/CON/x", false)]
    [InlineData("satellites/x.", false)]
    [InlineData("satellites/a:b", false)]
    [InlineData("", false)]
    public void PackagePath_Rule(string path, bool valid)
    {
        Assert.Equal(valid, PackagePath.Problem(path) == null);
    }

    [Theory]
    [InlineData("satellites/rates\u202Etxt.json")]
    [InlineData("satellites/rates\u200B.json")]
    [InlineData("satellites/\uFEFFrates.json")]
    [InlineData("satellites/rates\u00AD.json")]
    [InlineData("satellites/rates\U000E0001.json")]
    [InlineData("satellites/rates\u0007.json")]
    public void PackagePath_ControlOrFormatCharacter_IsRejected(string path)
    {
        Assert.Equal("control or format character in path", PackagePath.Problem(path));
    }

    [Theory]
    [InlineData("satellites/data-\u00FC.json")]
    [InlineData("satellites/data-\u00E9.json")]
    [InlineData("satellites/data-\u6570.json")]
    public void PackagePath_LettersOutsideAscii_AreValid(string path)
    {
        Assert.Null(PackagePath.Problem(path));
    }

    [Fact]
    public void PackagePath_Length()
    {
        Assert.NotNull(PackagePath.Problem(new string('a', 129)));
        Assert.NotNull(PackagePath.Problem(string.Join("/", Enumerable.Repeat(new string('a', 100), 3))));
        Assert.Null(PackagePath.Problem(new string('a', 128)));
    }

    [Theory]
    [InlineData("https://user:pass@example.org/doc")]
    [InlineData("https://example.org/doc?token=abc")]
    [InlineData("https://example.org/doc?api_key=abc")]
    // ReSharper disable StringLiteralTypo
    [InlineData("Authorization: Bearer abcdefghijklmnopqrstuvwxyz")]
    [InlineData("password=Hunter2Secret")]
    [InlineData("-----BEGIN RSA PRIVATE KEY-----")]
    [InlineData("ghp_abcdefghijklmnopqrstuvwxyz0123456789")]
    [InlineData("AKIAABCDEFGHIJKLMNOP")]
    public void Credential_IsFoundWithoutValue(string text)
    {
        var findings = CredentialScanner.Scan(text);

        Assert.NotEmpty(findings);
        foreach (var finding in findings)
        {
            Assert.DoesNotContain("Hunter2Secret", finding);
            Assert.DoesNotContain("abcdefghijklmnopqrstuvwxyz", finding);
            Assert.DoesNotContain("pass@", finding);
        }
    }
    // ReSharper restore StringLiteralTypo

    [Theory]
    [InlineData("https://example.org/doc?year=2026&page=3")]
    [InlineData("The password policy section 3")]
    [InlineData("Tax rate 7.5 per cent")]
    [InlineData("Basic allowance")]
    [InlineData("")]
    public void Credential_NotFound(string text)
    {
        Assert.Empty(CredentialScanner.Scan(text));
    }
}
