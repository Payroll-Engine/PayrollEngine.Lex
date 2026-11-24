using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Threading;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Opens a package archive and checks its entries before anything is read: package size, number of entries,
/// paths, duplicates, links and special file types, encryption and compression method. Entry content is read
/// with counting and hashing; the sizes in the ZIP headers are not trusted.
/// </summary>
internal sealed class PackageArchiveReader : IDisposable
{
    private const int UnixTypeMask = 0xF000;
    private const int UnixRegularFile = 0x8000;
    private const int UnixDirectory = 0x4000;
    private const int UnixLink = 0xA000;
    private const int DosReparsePoint = 0x400;

    private readonly FileStream stream;
    private readonly ZipArchive archive;
    private readonly Dictionary<string, ZipArchiveEntry> entries = new(StringComparer.Ordinal);

    private PackageArchiveReader(string path, PackageLimits limits, FileStream stream, ZipArchive archive, string sha256)
    {
        Path = path;
        Limits = limits;
        this.stream = stream;
        this.archive = archive;
        Sha256 = sha256;
    }

    /// <summary>Full path of the package file</summary>
    internal string Path { get; }

    /// <summary>Limits of the package</summary>
    internal PackageLimits Limits { get; }

    /// <summary>SHA-256 of the package file, lower-case hex</summary>
    internal string Sha256 { get; }

    /// <summary>File entries (no folder entries) by path</summary>
    internal IReadOnlyCollection<string> EntryPaths => entries.Keys;

    /// <summary>
    /// Open and check a package archive
    /// </summary>
    /// <exception cref="PackageFormatException">The archive violates a rule or a limit</exception>
    internal static PackageArchiveReader Open(string path, PackageLimits limits)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        limits ??= PackageLimits.Lex;
        var fullPath = System.IO.Path.GetFullPath(path);
        FileStream stream;
        try
        {
            stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new PackageFormatException($"Cannot open the package '{fullPath}': {exception.Message}", exception);
        }
        try
        {
            if (stream.Length > limits.MaxPackageBytes)
            {
                throw new PackageFormatException($"The package is larger than {limits.MaxPackageBytes} bytes.");
            }
            var sha256 = Convert.ToHexStringLower(SHA256.HashData(stream));
            stream.Position = 0;

            List<ZipDirectory.Entry> directory;
            ZipArchive archive;
            try
            {
                directory = ZipDirectory.Read(stream);
                stream.Position = 0;
                archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            }
            catch (InvalidDataException exception)
            {
                throw new PackageFormatException($"The package is no valid ZIP archive: {exception.Message}", exception);
            }

            var reader = new PackageArchiveReader(fullPath, limits, stream, archive, sha256);
            try
            {
                reader.CheckEntries(directory);
            }
            catch
            {
                reader.Dispose();
                throw;
            }
            return reader;
        }
        catch
        {
            // the reader owns the stream once it exists; disposing twice is harmless
            stream.Dispose();
            throw;
        }
    }

    private void CheckEntries(List<ZipDirectory.Entry> directory)
    {
        if (archive.Entries.Count != directory.Count)
        {
            throw new PackageFormatException("The central directory of the package is inconsistent.");
        }
        if (archive.Entries.Count > Limits.MaxEntries)
        {
            throw new PackageFormatException($"The package has more than {Limits.MaxEntries} entries.");
        }
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < archive.Entries.Count; i++)
        {
            var entry = archive.Entries[i];
            var name = entry.FullName;
            if (name.Contains('\\'))
            {
                throw new PackageFormatException($"Package entry '{name}': backslash in path.", name);
            }
            var isFolder = name.EndsWith('/');
            var relative = isFolder ? name[..^1] : name;
            var problem = PackagePath.Problem(relative, Limits.MaxPathLength, Limits.MaxSegmentLength);
            if (problem != null)
            {
                throw new PackageFormatException($"Package entry '{name}': {problem}.", name);
            }
            if (!names.Add(relative))
            {
                throw new PackageFormatException($"Package entry '{name}' is listed more than once.", name);
            }
            var unixType = (entry.ExternalAttributes >> 16) & UnixTypeMask;
            if (unixType == UnixLink)
            {
                throw new PackageFormatException($"Package entry '{name}' is a link.", name);
            }
            if (unixType != 0 && unixType != UnixRegularFile && unixType != UnixDirectory ||
                (entry.ExternalAttributes & DosReparsePoint) != 0)
            {
                throw new PackageFormatException($"Package entry '{name}' is no regular file.", name);
            }
            if (entry.IsEncrypted || directory[i].IsEncrypted)
            {
                throw new PackageFormatException($"Package entry '{name}' is encrypted.", name);
            }
            if (!directory[i].IsSupportedMethod)
            {
                throw new PackageFormatException($"Package entry '{name}': compression method {directory[i].Method} " +
                                                 "is not supported (Stored or Deflate only).", name);
            }
            if (isFolder)
            {
                continue;
            }
            if (entry.Length > Limits.MaxEntryBytes)
            {
                throw new PackageFormatException($"Package entry '{name}' is larger than {Limits.MaxEntryBytes} bytes.", name);
            }
            entries[name] = entry;
        }
    }

    /// <summary>The archive holds a file entry</summary>
    internal bool Contains(string path) => entries.ContainsKey(path);

    /// <summary>
    /// Read a small entry (manifest) with a size limit
    /// </summary>
    /// <exception cref="PackageFormatException">Missing entry or larger than the limit</exception>
    internal byte[] ReadSmall(string path, long maxBytes)
    {
        if (!entries.TryGetValue(path, out var entry))
        {
            throw new PackageFormatException($"The package has no '{path}'.", path);
        }
        using var source = entry.Open();
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = source.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (buffer.Length + read > maxBytes)
            {
                throw new PackageFormatException($"Package entry '{path}' is larger than {maxBytes} bytes.", path);
            }
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    /// <summary>
    /// Read an entry of a manifest file completely, checking size and hash
    /// </summary>
    /// <exception cref="PackageFormatException">Missing entry, size or hash differs</exception>
    internal byte[] ReadFile(PackageFileEntry file, CancellationToken cancellationToken = default)
    {
        using var buffer = new MemoryStream();
        Copy(file, buffer, cancellationToken);
        return buffer.ToArray();
    }

    /// <summary>
    /// Copy an entry of a manifest file to a stream while counting and hashing; stops at the first byte
    /// beyond the manifest size
    /// </summary>
    /// <exception cref="PackageFormatException">Missing entry, size or hash differs</exception>
    internal void Copy(PackageFileEntry file, Stream target, CancellationToken cancellationToken = default)
    {
        if (!entries.TryGetValue(file.Path, out var entry))
        {
            throw new PackageFormatException($"File '{file.Path}' is missing in the package.", file.Path);
        }
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var source = entry.Open();
        var chunk = new byte[81920];
        long total = 0;
        int read;
        while ((read = source.Read(chunk, 0, chunk.Length)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            total += read;
            if (total > file.Size)
            {
                throw new PackageFormatException($"File '{file.Path}' is larger than its size in the manifest.", file.Path);
            }
            hash.AppendData(chunk, 0, read);
            target?.Write(chunk, 0, read);
        }
        if (total != file.Size)
        {
            throw new PackageFormatException($"File '{file.Path}': size differs from the manifest.", file.Path);
        }
        var actual = Convert.ToHexStringLower(hash.GetHashAndReset());
        if (!PackageJson.SameHash(actual, file.Sha256))
        {
            throw new PackageFormatException($"File '{file.Path}': content differs from the manifest (sha256).", file.Path);
        }
    }

    /// <summary>
    /// Check the files of a manifest against the archive: every file present, sizes within the limits,
    /// every entry listed (except the manifest and the reserved names)
    /// </summary>
    /// <exception cref="PackageFormatException">A rule is violated</exception>
    internal void CheckListed(IReadOnlyCollection<PackageFileEntry> files, string manifestName, Func<string, bool> isReserved)
    {
        var listed = new HashSet<string>(StringComparer.Ordinal);
        long total = 0;
        foreach (var file in files)
        {
            if (file.Size > Limits.MaxEntryBytes)
            {
                throw new PackageFormatException($"File '{file.Path}' is larger than {Limits.MaxEntryBytes} bytes.", file.Path);
            }
            if (!entries.ContainsKey(file.Path))
            {
                throw new PackageFormatException($"File '{file.Path}' is missing in the package.", file.Path);
            }
            total += file.Size;
            listed.Add(file.Path);
        }
        if (total > Limits.MaxTotalBytes)
        {
            throw new PackageFormatException($"The files of the package are larger than {Limits.MaxTotalBytes} bytes.");
        }
        foreach (var path in entries.Keys)
        {
            if (!listed.Contains(path) && !string.Equals(path, manifestName, StringComparison.Ordinal) && !isReserved(path))
            {
                throw new PackageFormatException($"Package entry '{path}' is not listed in the manifest.", path);
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        archive?.Dispose();
        stream?.Dispose();
    }
}
