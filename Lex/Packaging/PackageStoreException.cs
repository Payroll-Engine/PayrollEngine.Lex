using System;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// The package store cannot be used: the folder is not permitted, the lock is held by another
/// process, or a version cannot be moved because a file is in use
/// </summary>
public sealed class PackageStoreException : Exception
{
    /// <summary>
    /// A store exception
    /// </summary>
    public PackageStoreException()
    {
    }

    /// <summary>
    /// A store exception with a message
    /// </summary>
    /// <param name="message">Message</param>
    public PackageStoreException(string message) :
        base(message)
    {
    }

    /// <summary>
    /// A store exception with a message and its cause
    /// </summary>
    /// <param name="message">Message</param>
    /// <param name="innerException">Cause</param>
    public PackageStoreException(string message, Exception innerException) :
        base(message, innerException)
    {
    }
}
