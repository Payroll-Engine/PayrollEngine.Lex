namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Profile entry in the manifest of a server package
/// </summary>
public sealed class ServerPackageProfile
{
    /// <summary>Profile name (a path segment, unique ignoring case)</summary>
    public string Name { get; init; }

    /// <summary>Path of the profile file below <c>config/</c>, listed in the package files</summary>
    public string File { get; init; }

    /// <summary>Description of the profile</summary>
    public string Description { get; init; }
}
