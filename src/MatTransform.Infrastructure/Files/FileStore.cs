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
    /// <summary>Not in the names that the web server gives the files somebody is sending: they lie in the same folder.</summary>
    private const char OwnerEnd = '~';

    /// <summary>Younger files without a delivery may belong to something that is happening right now.</summary>
    private static readonly TimeSpan Grace = TimeSpan.FromDays(1);

    /// <summary>As long as somebody may notice that the database is an old one.</summary>
    private static readonly TimeSpan Aside = TimeSpan.FromDays(30);

    private readonly string _files;
    private readonly string _temp;
    private readonly string _left;
    private readonly TimeProvider _clock;

    public FileStore(FixedSettings settings, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _clock = clock;
        _files = Directory.CreateDirectory(Path.Combine(settings.DataFolder, "files")).FullName;
        _temp = Path.Combine(settings.DataFolder, "tmp"); // on the same disk, so that a finished file only has to be moved
        _left = Directory.CreateDirectory(Path.Combine(settings.DataFolder, "left")).FullName;
        Free = () => new DriveInfo(_files).AvailableFreeSpace;
    }

    /// <summary>Where files lie that are not finished. The web server puts there what somebody is sending. Whoever tidies up on the disk may take the folder away, so it is made whenever it is needed.</summary>
    public string TempFolder => Directory.CreateDirectory(_temp).FullName;

    /// <summary>How much still fits on the disk.</summary>
    internal Func<long> Free { get; set; }

    /// <summary>Whether so much more can come in and there is still something left.</summary>
    public bool HasRoomFor(long size) => Free() >= Limits.FreeSpace + size;

    /// <summary>Writes the file down, and counts it and takes its fingerprint on the way.</summary>
    /// <returns>Nothing when it is larger than allowed.</returns>
    internal async Task<ReceivedFile?> ReceiveAsync(Stream source, long most, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(source);
        var path = Path.Combine(TempFolder, Path.GetRandomFileName());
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

    /// <summary>Gives a file to its delivery. After an older database came back there may be a file with this number already.</summary>
    internal void Keep(ReceivedFile file, long delivery)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (Directory.Exists(FolderOf(delivery)))
        {
            SetAside(delivery);
        }

        File.Move(file.Path, Path.Combine(Directory.CreateDirectory(FolderOf(delivery)).FullName, Original));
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

    /// <summary>A file that is about to be written.</summary>
    /// <param name="owner">Letters, digits and hyphens that name who writes it. When nobody of that name works any more the file is a half one, see <see cref="ClearHalf"/>.</param>
    internal StagedFile Stage(string owner) => new(Path.Combine(TempFolder, $"{owner}{OwnerEnd}{Path.GetRandomFileName()}"), () => HasRoomFor(0));

    /// <summary>Whose files are lying there half written.</summary>
    internal IReadOnlySet<string> Owners() => new DirectoryInfo(TempFolder).EnumerateFiles().Select(OwnerOf).OfType<string>().ToHashSet(StringComparer.Ordinal);

    /// <summary>Deletes what these have left behind.</summary>
    internal void ClearHalf(IReadOnlySet<string> gone)
    {
        foreach (var file in new DirectoryInfo(TempFolder).EnumerateFiles().Where(file => OwnerOf(file) is { } owner && gone.Contains(owner)))
        {
            Try(file.Delete);
        }
    }

    /// <summary>Gives a finished file to its delivery, whose folder is there because of the original.</summary>
    /// <returns>What it is called on the disk.</returns>
    internal string Keep(StagedFile file, long delivery)
    {
        ArgumentNullException.ThrowIfNull(file);
        var name = RandomNumberGenerator.GetString("abcdefghijklmnopqrstuvwxyz", 12);
        File.Move(file.Path, Path.Combine(FolderOf(delivery), name));
        return name;
    }

    /// <summary>A file that was written for a delivery.</summary>
    /// <param name="name">What <see cref="Keep(StagedFile, long)"/> has said.</param>
    /// <exception cref="IOException">The file is not there any more.</exception>
    internal FileStream Open(long delivery, string name) =>
        new(Path.Combine(FolderOf(delivery), name), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, bufferSize: 64 * 1024);

    /// <summary>Whether a file is still there. Somebody may have brought back an old folder with a newer database.</summary>
    /// <param name="name">Nothing for the file as it came.</param>
    internal bool Has(long delivery, string? name = null) => File.Exists(Path.Combine(FolderOf(delivery), name ?? Original));

    internal void Delete(long delivery, IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            Try(() => File.Delete(Path.Combine(FolderOf(delivery), name)));
        }
    }

    /// <summary>Deletes the files of a delivery. What cannot be deleted now goes with <see cref="ClearAsync"/>.</summary>
    public void Delete(long delivery) => Delete(FolderOf(delivery));

    /// <summary>
    /// Deletes files that never came in completely. Those of a delivery that the database does not know are set aside for a month: the database may be an old one that somebody has
    /// brought back.
    /// </summary>
    /// <param name="existing">Which of these deliveries there are, with the names of the files that were written for them.</param>
    /// <returns>How many were set aside.</returns>
    public async Task<int> ClearAsync(Func<IReadOnlyList<long>, Task<IReadOnlyDictionary<long, IReadOnlySet<string>>>> existing)
    {
        ArgumentNullException.ThrowIfNull(existing);
        var now = _clock.GetUtcNow().UtcDateTime;
        foreach (var file in new DirectoryInfo(TempFolder).EnumerateFiles().Where(file => file.LastWriteTimeUtc < now - Grace))
        {
            Try(file.Delete);
        }

        foreach (var folder in new DirectoryInfo(_left).EnumerateDirectories().Where(folder => folder.LastWriteTimeUtc < now - Aside))
        {
            Delete(folder.FullName);
        }

        var aside = 0;
        foreach (var group in new DirectoryInfo(_files).EnumerateDirectories())
        {
            var numbers = group.EnumerateDirectories().Where(folder => folder.LastWriteTimeUtc < now - Grace)
                .Select(folder => long.TryParse(folder.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0).Where(number => number > 0).ToList();
            if (numbers.Count == 0)
            {
                continue;
            }

            var there = await existing(numbers);
            foreach (var (number, written) in there)
            {
                ClearLost(number, written, now - Grace);
            }

            foreach (var number in numbers.Where(number => !there.ContainsKey(number)))
            {
                Try(() =>
                {
                    SetAside(number);
                    aside++;
                });
            }
        }

        return aside;
    }

    /// <summary>A program that dies between writing a file and saying so to the database leaves one that nobody knows.</summary>
    private void ClearLost(long delivery, IReadOnlySet<string> written, DateTime before)
    {
        var lost = new DirectoryInfo(FolderOf(delivery)).EnumerateFiles().Where(file => file.Name != Original && !written.Contains(file.Name) && file.LastWriteTimeUtc < before);
        Delete(delivery, [.. lost.Select(file => file.Name)]);
    }

    /// <summary>The folder begins with the number, and the time makes it the only one of its name.</summary>
    private void SetAside(long delivery)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        var place = Path.Combine(_left, string.Create(CultureInfo.InvariantCulture, $"{delivery}-{now:yyyyMMddHHmmssfff}"));
        Directory.Move(FolderOf(delivery), place);
        Directory.SetLastWriteTimeUtc(place, now); // the month begins now
    }

    /// <returns>Nothing for a file that somebody is sending.</returns>
    private static string? OwnerOf(FileInfo file) => file.Name.IndexOf(OwnerEnd, StringComparison.Ordinal) is var end and > 0 ? file.Name[..end] : null;

    private static void Delete(string folder) => Try(() => Directory.Delete(folder, recursive: true));

    private static void Try(Action change)
    {
        try
        {
            change();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // gone already, or somebody still reads it: the next round takes it
        }
    }

    private string FolderOf(long delivery) =>
        Path.Combine(_files, (delivery / 1000).ToString(CultureInfo.InvariantCulture), delivery.ToString(CultureInfo.InvariantCulture));
}
