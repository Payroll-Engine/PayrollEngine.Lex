using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Detection of credentials in texts: user information, secret query and path parameters in URLs,
/// authorization schemes with a value, secret assignments, private keys and known token formats.
/// There is no exception list. A finding names the kind of credential, never the value.
/// </summary>
internal static partial class CredentialScanner
{
    /// <summary>Query parameter names that carry credentials (exact name, ignoring case)</summary>
    private static readonly HashSet<string> SecretParameters = new(StringComparer.OrdinalIgnoreCase)
    {
        "token", "access_token", "id_token", "refresh_token", "auth", "authorization", "code", "key", "apikey",
        // ReSharper disable StringLiteralTypo
        "api_key", "api-key", "secret", "client_secret", "password", "passwd", "pwd", "pass", "session", "sessionid",
        "sid", "jsessionid", "phpsessid", "sig", "signature", "x-amz-signature", "x-amz-credential",
        // ReSharper restore StringLiteralTypo
        "x-amz-security-token", "ticket"
    };

    [GeneratedRegex(@"https?://[^\s""'<>]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UrlPattern();

    [GeneratedRegex(@"\bBearer\s+[A-Za-z0-9\-._~+/]{16,}=*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BearerPattern();

    [GeneratedRegex(@"\bBasic\s+(?<value>[A-Za-z0-9+/]{4,}={0,2})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BasicPattern();

    [GeneratedRegex(@"\bAuthorization\s*:\s*\S", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AuthorizationPattern();

    [GeneratedRegex(@"\b(?<name>password|pwd|token|apikey|api_key|secret)\s*=\s*[^\s&""'<>;,]+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AssignmentPattern();

    [GeneratedRegex("-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----", RegexOptions.CultureInvariant)]
    private static partial Regex PrivateKeyPattern();

    [GeneratedRegex(@"eyJ[A-Za-z0-9_-]+\.eyJ[A-Za-z0-9_-]+\.", RegexOptions.CultureInvariant)]
    private static partial Regex JwtPattern();

    [GeneratedRegex(@"\b(ghp_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,})", RegexOptions.CultureInvariant)]
    private static partial Regex GitHubPattern();

    // ReSharper disable once StringLiteralTypo
    [GeneratedRegex(@"\bglpat-[A-Za-z0-9_-]{20,}", RegexOptions.CultureInvariant)]
    private static partial Regex GitLabPattern();

    // ReSharper disable StringLiteralTypo
    [GeneratedRegex(@"\bxox[abprs]-[A-Za-z0-9-]{10,}", RegexOptions.CultureInvariant)]
    // ReSharper restore StringLiteralTypo
    private static partial Regex SlackPattern();

    // ReSharper disable once StringLiteralTypo
    [GeneratedRegex(@"\bAKIA[0-9A-Z]{16}\b", RegexOptions.CultureInvariant)]
    private static partial Regex AwsKeyPattern();

    [GeneratedRegex(@"\bsk_live_[A-Za-z0-9]{10,}", RegexOptions.CultureInvariant)]
    private static partial Regex StripePattern();

    /// <summary>
    /// Findings of all strings of a JSON document, each with the JSON path of the string
    /// (e.g. <c>values[12].sourceUrls[0]</c>)
    /// </summary>
    internal static List<(string Path, string Finding)> ScanJson(JsonElement root)
    {
        var findings = new List<(string Path, string Finding)>();
        Walk(root, string.Empty, findings);
        return findings;
    }

    private static void Walk(JsonElement element, string path, List<(string Path, string Finding)> findings)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    var propertyPath = string.IsNullOrEmpty(path) ? property.Name : path + "." + property.Name;
                    // a property name can carry a credential too
                    findings.AddRange(Scan(property.Name).Select(x => (propertyPath, x)));
                    Walk(property.Value, propertyPath, findings);
                }
                break;
            case JsonValueKind.Array:
                var index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    Walk(item, $"{path}[{index++}]", findings);
                }
                break;
            case JsonValueKind.String:
                findings.AddRange(Scan(element.GetString()).Select(x => (path, x)));
                break;
        }
    }

    /// <summary>
    /// Findings of a text, each finding once; empty when the text holds no credential
    /// </summary>
    internal static List<string> Scan(string text)
    {
        var findings = new List<string>();
        if (string.IsNullOrEmpty(text))
        {
            return findings;
        }
        foreach (Match match in UrlPattern().Matches(text))
        {
            ScanUrl(match.Value, findings);
        }
        if (BearerPattern().IsMatch(text))
        {
            Add(findings, "authorization scheme 'Bearer' with a value");
        }
        foreach (Match match in BasicPattern().Matches(text))
        {
            if (IsBasicCredential(match.Groups["value"].Value))
            {
                Add(findings, "authorization scheme 'Basic' with a value");
            }
        }
        if (AuthorizationPattern().IsMatch(text))
        {
            Add(findings, "authorization header");
        }
        foreach (Match match in AssignmentPattern().Matches(text))
        {
            Add(findings, $"secret assignment '{match.Groups["name"].Value.ToLowerInvariant()}='");
        }
        if (PrivateKeyPattern().IsMatch(text))
        {
            Add(findings, "private key");
        }
        if (JwtPattern().IsMatch(text))
        {
            Add(findings, "JSON web token");
        }
        if (GitHubPattern().IsMatch(text))
        {
            Add(findings, "GitHub token");
        }
        if (GitLabPattern().IsMatch(text))
        {
            Add(findings, "GitLab token");
        }
        if (SlackPattern().IsMatch(text))
        {
            Add(findings, "Slack token");
        }
        if (AwsKeyPattern().IsMatch(text))
        {
            Add(findings, "AWS access key");
        }
        if (StripePattern().IsMatch(text))
        {
            Add(findings, "Stripe live key");
        }
        return findings;
    }

    private static void ScanUrl(string url, List<string> findings)
    {
        // trailing punctuation of the surrounding sentence is no part of the URL
        url = url.TrimEnd('.', ',', ';', ')', ']', '}');
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return;
        }
        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            Add(findings, "user information in URL");
        }
        if (uri.AbsolutePath.Contains(";jsessionid=", StringComparison.OrdinalIgnoreCase) ||
            url.Contains(";jsessionid=", StringComparison.OrdinalIgnoreCase))
        {
            Add(findings, "path parameter 'jsessionid'");
        }
        var query = uri.Query.TrimStart('?');
        if (string.IsNullOrEmpty(query))
        {
            return;
        }
        foreach (var part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = part.IndexOf('=');
            var name = Uri.UnescapeDataString(separator < 0 ? part : part[..separator]).Trim();
            if (SecretParameters.Contains(name))
            {
                Add(findings, $"query parameter '{name.ToLowerInvariant()}'");
            }
        }
    }

    /// <summary>A Basic value is a credential when it decodes to text with user and password</summary>
    private static bool IsBasicCredential(string value)
    {
        if (value.Length % 4 != 0)
        {
            return false;
        }
        try
        {
            var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(value));
            return decoded.Contains(':') && !decoded.Any(char.IsControl);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static void Add(List<string> findings, string finding)
    {
        if (!findings.Contains(finding))
        {
            findings.Add(finding);
        }
    }
}
