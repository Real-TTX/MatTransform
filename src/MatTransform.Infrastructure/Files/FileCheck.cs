using System.IO.Compression;
using MatTransform.Core;
using MatTransform.Core.Deliveries;
using MatTransform.Engine.Reading;

namespace MatTransform.Infrastructure.Files;

/// <summary>The engine could read the file, but this app does not do it.</summary>
internal sealed class UnreadableException(FileTrouble trouble) : Exception(trouble.ToString())
{
    public FileTrouble Trouble { get; } = trouble;
}

/// <summary>Looks at how large a file becomes before it is opened: what does not fit into the memory ends the whole program.</summary>
internal static class FileCheck
{
    /// <summary>A text or a workbook above these needs so much memory that nothing else may be read beside it.</summary>
    internal const long HeavyText = 30 * 1024 * 1024;
    internal const long HeavyWorkbook = 300 * 1024 * 1024;

    /// <returns>Whether it is heavy.</returns>
    /// <exception cref="UnreadableException">It is too large.</exception>
    public static bool Demand(Stream stream, FileKind kind)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (kind == FileKind.Json && stream.Length > Limits.JsonFile)
        {
            throw new UnreadableException(FileTrouble.JsonTooLarge);
        }

        return kind == FileKind.Excel ? Unpacked(stream) > HeavyWorkbook : stream.Length > HeavyText;
    }

    /// <summary>The sizes stand at the end of a ZIP, and nothing is unpacked beyond them. An old workbook is not packed.</summary>
    private static long Unpacked(Stream stream)
    {
        stream.Position = 0;
        Span<byte> start = stackalloc byte[2];
        if (stream.ReadAtLeast(start, 2, throwOnEndOfStream: false) < 2 || !start.SequenceEqual("PK"u8))
        {
            return stream.Length;
        }

        stream.Position = 0;
        try
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            var size = zip.Entries.Sum(entry => entry.Length);
            var texts = zip.Entries.Where(entry => entry.Name.StartsWith("sharedStrings", StringComparison.OrdinalIgnoreCase)).Sum(entry => entry.Length);
            return size <= Limits.Unpacked && texts <= Limits.UnpackedTexts && zip.Entries.Count <= Limits.PackedParts ? size : throw new UnreadableException(FileTrouble.PackedTooTightly);
        }
        catch (Exception ex) when (ex is InvalidDataException or OverflowException)
        {
            throw new ReadException(ReadProblem.Damaged, ex.Message, ex);
        }
    }
}
