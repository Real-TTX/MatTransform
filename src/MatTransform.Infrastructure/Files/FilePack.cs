using System.IO.Compression;
using MatTransform.Infrastructure.Deliveries;

namespace MatTransform.Infrastructure.Files;

/// <summary>Several files as one ZIP. It is written while it is sent, so it needs no room on the disk.</summary>
public static class FilePack
{
    /// <param name="files">They are closed afterwards.</param>
    /// <param name="local">Makes the time of the people of a time: a ZIP knows no zone.</param>
    public static async Task WriteAsync(Stream target, IReadOnlyList<WrittenFile> files, Func<DateTime, DateTime> local, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(local);
        try
        {
            await using var zip = await ZipArchive.CreateAsync(target, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: null, cancel);
            foreach (var file in files)
            {
                var entry = zip.CreateEntry(file.Name, CompressionLevel.Fastest);
                entry.LastWriteTime = new DateTimeOffset(local(file.At), TimeSpan.Zero);
                await using var into = await entry.OpenAsync(cancel);
                await file.Content.CopyToAsync(into, cancel);
            }
        }
        finally
        {
            foreach (var file in files)
            {
                await file.Content.DisposeAsync();
            }
        }
    }
}
