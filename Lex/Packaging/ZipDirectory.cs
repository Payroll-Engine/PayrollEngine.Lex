using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace PayrollEngine.Lex.Packaging;

/// <summary>
/// Reads the central directory of a ZIP archive for the values the framework archive does not expose
/// (compression method, general purpose flags), in the order of the directory
/// </summary>
internal static class ZipDirectory
{
    private const uint EndSignature = 0x06054b50;
    private const uint Zip64LocatorSignature = 0x07064b50;
    private const uint Zip64EndSignature = 0x06064b50;
    private const uint EntrySignature = 0x02014b50;
    private const int EndSize = 22;
    private const int MaxCommentLength = 0xFFFF;
    private const long MaxDirectorySize = 64L * 1024 * 1024;

    /// <summary>Compression method and flags of one directory entry</summary>
    internal readonly record struct Entry(ushort Method, ushort Flags)
    {
        /// <summary>Stored (0) or Deflate (8)</summary>
        internal bool IsSupportedMethod => Method is 0 or 8;

        /// <summary>Encryption flag (bit 0) or strong encryption (bit 6)</summary>
        internal bool IsEncrypted => (Flags & 0x0041) != 0;
    }

    /// <summary>
    /// Entries of the central directory in directory order
    /// </summary>
    /// <exception cref="InvalidDataException">No valid central directory</exception>
    internal static List<Entry> Read(Stream stream)
    {
        var length = stream.Length;
        if (length < EndSize)
        {
            throw new InvalidDataException("The file is too small for a ZIP archive.");
        }

        // end of central directory: the last signature within the maximum comment length
        var tailLength = (int)Math.Min(length, EndSize + MaxCommentLength);
        var tail = ReadAt(stream, length - tailLength, tailLength);
        var endIndex = -1;
        for (var i = tail.Length - EndSize; i >= 0; i--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(i)) == EndSignature)
            {
                endIndex = i;
                break;
            }
        }
        if (endIndex < 0)
        {
            throw new InvalidDataException("End of central directory not found.");
        }
        var end = tail.AsSpan(endIndex);
        long count = BinaryPrimitives.ReadUInt16LittleEndian(end[10..]);
        long size = BinaryPrimitives.ReadUInt32LittleEndian(end[12..]);
        long offset = BinaryPrimitives.ReadUInt32LittleEndian(end[16..]);

        if (count == 0xFFFF || size == 0xFFFFFFFF || offset == 0xFFFFFFFF)
        {
            var endPosition = length - tailLength + endIndex;
            if (endPosition < 20)
            {
                throw new InvalidDataException("ZIP64 locator missing.");
            }
            var locator = ReadAt(stream, endPosition - 20, 20);
            if (BinaryPrimitives.ReadUInt32LittleEndian(locator) != Zip64LocatorSignature)
            {
                throw new InvalidDataException("ZIP64 locator missing.");
            }
            var zip64Offset = BinaryPrimitives.ReadInt64LittleEndian(locator.AsSpan(8));
            if (zip64Offset < 0 || zip64Offset > length - 56)
            {
                throw new InvalidDataException("Invalid ZIP64 end of central directory.");
            }
            var zip64 = ReadAt(stream, zip64Offset, 56);
            if (BinaryPrimitives.ReadUInt32LittleEndian(zip64) != Zip64EndSignature)
            {
                throw new InvalidDataException("Invalid ZIP64 end of central directory.");
            }
            count = BinaryPrimitives.ReadInt64LittleEndian(zip64.AsSpan(32));
            size = BinaryPrimitives.ReadInt64LittleEndian(zip64.AsSpan(40));
            offset = BinaryPrimitives.ReadInt64LittleEndian(zip64.AsSpan(48));
        }
        if (offset < 0 || size < 0 || size > MaxDirectorySize || offset + size > length || count < 0)
        {
            throw new InvalidDataException("Invalid central directory.");
        }

        var directory = ReadAt(stream, offset, (int)size);
        var entries = new List<Entry>();
        var position = 0;
        while (position + 46 <= directory.Length &&
               BinaryPrimitives.ReadUInt32LittleEndian(directory.AsSpan(position)) == EntrySignature)
        {
            var span = directory.AsSpan(position);
            var flags = BinaryPrimitives.ReadUInt16LittleEndian(span[8..]);
            var method = BinaryPrimitives.ReadUInt16LittleEndian(span[10..]);
            var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(span[28..]);
            var extraLength = BinaryPrimitives.ReadUInt16LittleEndian(span[30..]);
            var commentLength = BinaryPrimitives.ReadUInt16LittleEndian(span[32..]);
            entries.Add(new Entry(method, flags));
            position += 46 + nameLength + extraLength + commentLength;
        }
        if (entries.Count != count)
        {
            throw new InvalidDataException("The central directory does not match its entry count.");
        }
        return entries;
    }

    private static byte[] ReadAt(Stream stream, long offset, int count)
    {
        var buffer = new byte[count];
        stream.Seek(offset, SeekOrigin.Begin);
        stream.ReadExactly(buffer);
        return buffer;
    }
}
