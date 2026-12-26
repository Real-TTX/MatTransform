using System.Buffers;
using System.Globalization;
using System.Security.Cryptography;
using MatTransform.Core;
using MatTransform.Infrastructure.Settings;

namespace MatTransform.Infrastructure.Files;

/// <summary>A file that has come in completely and belongs to no delivery yet.</summary>
internal sealed record ReceivedFile(string Path, long Size, string Sha256);

/// <summary>
/// Keeps the files of the deliveries. Their paths are made of numbers and letters of this program only: the name of a file that somebody has sent is never part of one.
/// </summary>
public sealed class FileStore
{
    private const string Original = "original";

    private readonly string _files;
    private readonly string _temp;

    public FileStore(FixedSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _files = Directory.CreateDirectory(Path.Combine(settings.DataFolder, "files")).FullName;
        _temp = Directory.CreateDirectory(Path.Combine(settings.DataFolder, "tmp")).FullName; // on the same disk, so that a finished file only has to be moved
        Free = () => new DriveInfo(_files).AvailableFreeSpace;
    }

    /// <summary>How much still fits on the disk.</summary>
    internal Func<long> Free { get; set; }

    /// <summary>Whether so much more can come in and there is still something left.</summary>
    public bool HasRoomFor(long size) => Free() >= Limits.FreeSpace + size;

    /// <summary>Writes the file down, and counts it and takes its fingerprint on the way.</summary>
    /// <returns>Nothing when it is larger than allowed.</returns>
    internal async Task<ReceivedFile?> ReceiveAsync(Stream source, long most, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(source);
        var path = Path.Combine(_temp, Path.GetRandomFileName());
        var buffer = ArrayPool<byte>.Shared.Rent(80 * 1024);
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var size = 0L;
            await using (var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 0, FileOptions.Asynchronous))
            {
                while (await source.ReadAsync(buffer, cancel) is var read and > 0)
                {
                    size += read;
                    if (size > most)
                    {
                        break;
                    }

                    hash.AppendData(buffer, 0, read);
                    await target.WriteAsync(buffer.AsMemory(0, read), cancel);
                }
            }

            if (size <= most)
            {
                return new ReceivedFile(path, size, Convert.ToHexStringLower(hash.GetHashAndReset()));
            }

            File.Delete(path);
            return null;
        }
        catch
        {
            File.Delete(path);
            throw;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>Gives a file to its delivery.</summary>
    internal void Keep(ReceivedFile file, long delivery)
    {
        ArgumentNullException.ThrowIfNull(file);
        File.Move(file.Path, Path.Combine(Directory.CreateDirectory(FolderOf(delivery)).FullName, Original), overwrite: true);
    }

    /// <summary>Throws a file away that nobody has taken.</summary>
    internal static void Drop(ReceivedFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        File.Delete(file.Path);
    }

    /// <exception cref="IOException">The file is not there any more.</exception>
    public FileStream Open(long delivery) =>
        new(Path.Combine(FolderOf(delivery), Original), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, bufferSize: 64 * 1024); // it may be deleted while somebody reads

    /// <summary>Deletes the files of a delivery. What cannot be deleted now goes with <see cref="ClearAsync"/>.</summary>
    public void Delete(long delivery) => Delete(FolderOf(delivery));

    /// <summary>Deletes what was left over: files that never came in completely, and those whose delivery is gone.</summary>
    /// <param name="before">Younger ones may belong to something that is happening right now.</param>
    /// <param name="existing">Which of these deliveries there are.</param>
    public async Task ClearAsync(DateTime before, Func<IReadOnlyList<long>, Task<IReadOnlySet<long>>> existing)
    {
        ArgumentNullException.ThrowIfNull(existing);
        foreach (var file in new DirectoryInfo(_temp).EnumerateFiles().Where(file => file.LastWriteTimeUtc < before))
        {
            Try(file.Delete);
        }

        foreach (var group in new DirectoryInfo(_files).EnumerateDirectories())
        {
            var numbers = group.EnumerateDirectories().Where(folder => folder.LastWriteTimeUtc < before)
                .Select(folder => long.TryParse(folder.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0).Where(number => number > 0).ToList();
            if (numbers.Count == 0)
            {
                continue;
            }

            var there = await existing(numbers);
            foreach (var number in numbers.Where(number => !there.Contains(number)))
            {
                Delete(number);
            }
        }
    }

    private static void Delete(string folder) => Try(() => Directory.Delete(folder, recursive: true));

    private static void Try(Action delete)
    {
        try
        {
            delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // gone already, or somebody still reads it: the next round takes it
        }
    }

    private string FolderOf(long delivery) =>
        Path.Combine(_files, (delivery / 1000).ToString(CultureInfo.InvariantCulture), delivery.ToString(CultureInfo.InvariantCulture));
}
