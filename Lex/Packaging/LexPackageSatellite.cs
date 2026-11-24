using System.Collections.Generic;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Data satellite in the lex package manifest
/// </summary>
public sealed class LexPackageSatellite
{
    /// <summary>Satellite folder name, unique in the package</summary>
    public string Name { get; init; }

    /// <summary>Authority, from the snapshot</summary>
    public string Authority { get; init; }

    /// <summary>Lex regulation (e.g. <c>Data.Tax</c>), from the snapshot</summary>
    public string Regulation { get; init; }

    /// <summary>Effective date (<c>yyyy-MM-dd</c>), from the snapshot</summary>
    public string ValidFrom { get; init; }

    /// <summary>Regulation name from regulation-package.json of the satellite</summary>
    public string RegulationName { get; init; }

    /// <summary>Source hash of the snapshot, unchanged</summary>
    public string SourceHash { get; init; }

    /// <summary>The snapshot file <c>satellites/&lt;name&gt;/snapshot.json</c></summary>
    public PackageFileEntry Snapshot { get; init; }

    /// <summary>The lookup index <c>satellites/&lt;name&gt;/regulation-index.json</c></summary>
    public PackageFileEntry Index { get; init; }

    /// <summary>Packed files, sorted by path (ordinal)</summary>
    public List<LexPackageFile> Files { get; init; } = [];

    /// <summary>Evidence documents left out individually (evidence level <c>evidence</c> only)</summary>
    public List<LexOmittedFile> OmittedFiles { get; init; } = [];
}
