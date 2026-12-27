using System.IO.Compression;
using System.Xml;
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
            return size <= Limits.Unpacked && zip.Entries.Count <= Limits.PackedParts && InMemory(zip) <= Limits.UnpackedTexts ? size : throw new UnreadableException(FileTrouble.PackedTooTightly);
        }
        catch (Exception ex) when (ex is InvalidDataException or OverflowException)
        {
            throw new ReadException(ReadProblem.Damaged, ex.Message, ex);
        }
    }

    /// <summary>The texts and formats of all cells lie in memory while a workbook is read. A program may name these parts as it likes, only the relationships say which they are.</summary>
    private static long InMemory(ZipArchive zip)
    {
        var names = zip.Entries.Where(entry => entry.FullName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase)).SelectMany(Shared).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return zip.Entries.Where(entry => names.Contains(FileName(entry.FullName))).Sum(entry => entry.Length);
    }

    private static List<string> Shared(ZipArchiveEntry relationships)
    {
        var names = new List<string>();
        try
        {
            using var reader = XmlReader.Create(relationships.Open(), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, CloseInput = true });
            while (reader.Read())
            {
                if (reader.LocalName == "Relationship" && reader.GetAttribute("Type") is { } type && (type.EndsWith("/sharedStrings", StringComparison.Ordinal) || type.EndsWith("/styles", StringComparison.Ordinal)))
                {
                    names.Add(FileName(reader.GetAttribute("Target") ?? string.Empty));
                }
            }
        }
        catch (XmlException)
        {
            // the reader for Excel says what is wrong with it, when it matters
        }

        return names;
    }

    private static string FileName(string path) => path[(path.LastIndexOfAny(['/', '\\']) + 1)..];
}
