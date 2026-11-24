using System;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// A package, manifest or declaration is invalid: format, path, limit, hash or size violation, a newer format,
/// or the same version installed with different content
/// </summary>
public sealed class PackageFormatException : Exception
{
    /// <summary>
    /// A format exception
    /// </summary>
    public PackageFormatException()
    {
    }

    /// <summary>
    /// A format exception with a message
    /// </summary>
    /// <param name="message">Message</param>
    public PackageFormatException(string message) :
        base(message)
    {
    }

    /// <summary>
    /// A format exception with a message and its cause
    /// </summary>
    /// <param name="message">Message</param>
    /// <param name="innerException">Cause</param>
    public PackageFormatException(string message, Exception innerException) :
        base(message, innerException)
    {
    }

    /// <summary>
    /// A format exception about one entry of the package
    /// </summary>
    /// <param name="message">Message</param>
    /// <param name="entryPath">Path of the entry in the package</param>
    public PackageFormatException(string message, string entryPath) :
        base(message)
    {
        EntryPath = entryPath;
    }

    /// <summary>Path of the package entry the problem concerns, null when it concerns the whole package</summary>
    public string EntryPath { get; }
}
