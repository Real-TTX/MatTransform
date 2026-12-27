using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using MatTransform.Core;
using MatTransform.Infrastructure.Files;
using MatTransform.Infrastructure.Settings;

namespace MatTransform.Infrastructure.Backup;

/// <summary>Why a backup was made. The name stands in the name of the file.</summary>
public enum BackupOccasion
{
    /// <summary>By itself, every night.</summary>
    Nightly,

    /// <summary>Somebody wanted it. It stays until somebody deletes it.</summary>
    Manual,

    /// <summary>By itself, before another one was restored.</summary>
    Before,
}

/// <param name="At">When it was made, by the clock on the wall.</param>
public sealed record BackupLine(string Name, BackupOccasion Occasion, DateTime At, long Size);

/// <summary>The folder with the backups. It is the list: what lies there under a name of this program is a backup, and what somebody else has put there is left alone.</summary>
public sealed partial class BackupStore
{
    /// <summary>How long the ones stay that were made by themselves.</summary>
    public const int KeepDays = 30;

    /// <summary>So many of them stay however old they are: the app may have been off for a while.</summary>
    internal const int KeepAlways = 3;

    /// <summary>How long somebody may look at a file that was sent before it is restored.</summary>
    private static readonly TimeSpan Waiting = TimeSpan.FromHours(1);

    private const string Pattern = "yyyyMMdd-HHmmss";
    private readonly string _folder;
    private readonly string _temp;
    private readonly FileStore _files;
    private readonly FixedSettings _settings;
    private readonly TimeProvider _clock;

    public BackupStore(FixedSettings settings, FileStore files, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(settings);
        (_settings, _files, _clock) = (settings, files, clock);
        _folder = Path.Combine(settings.DataFolder, "backups");
        _temp = Path.Combine(settings.DataFolder, "tmp"); // on the same disk, so that a finished file only has to be moved
    }

    /// <summary>All backups, the newest first.</summary>
    public IReadOnlyList<BackupLine> List() =>
        !Directory.Exists(_folder) ? [] : [.. new DirectoryInfo(_folder).EnumerateFiles().Select(LineOf).OfType<BackupLine>().OrderByDescending(line => line.At).ThenByDescending(line => line.Name, StringComparer.Ordinal)];

    /// <summary>A backup for reading.</summary>
    /// <exception cref="NotFoundException">There is none of this name.</exception>
    public FileStream Open(string name) => Reading(PathOf(name));

    /// <exception cref="NotFoundException">There is none of this name.</exception>
    public void Delete(string name)
    {
        var path = PathOf(name);
        if (!File.Exists(path))
        {
            throw new NotFoundException();
        }

        File.Delete(path);
    }

    /// <summary>A file that is about to become a backup.</summary>
    internal StagedFile Stage()
    {
        Directory.CreateDirectory(_folder); // somebody may have taken it away
        return new StagedFile(Path.Combine(_temp, Path.GetRandomFileName()), () => _files.HasRoomFor(0));
    }

    /// <summary>Puts a finished file into the folder. From this moment on it is a backup, and never half of one.</summary>
    /// <returns>What it is called.</returns>
    internal string Keep(StagedFile file, BackupOccasion occasion)
    {
        ArgumentNullException.ThrowIfNull(file);
        var sign = RandomNumberGenerator.GetString("abcdefghijkmnpqrstuvwxyz23456789", 4); // two may be made in the same second
        var name = string.Create(CultureInfo.InvariantCulture, $"mattransform-{_settings.Now(_clock).ToString(Pattern, CultureInfo.InvariantCulture)}-{occasion.ToString().ToLowerInvariant()}-{sign}.json");
        File.Move(file.Path, Path.Combine(_folder, name));
        return name;
    }

    /// <summary>Deletes the old ones among those that were made by themselves.</summary>
    internal void Clear()
    {
        var before = _settings.Now(_clock).AddDays(-KeepDays);
        foreach (var old in List().Where(line => line.Occasion != BackupOccasion.Manual).Skip(KeepAlways).Where(line => line.At < before))
        {
            File.Delete(Path.Combine(_folder, old.Name));
        }
    }

    /// <summary>Takes in a file that somebody sends, to look at it first.</summary>
    /// <returns>By this the same person finds it again.</returns>
    /// <exception cref="RuleException">It is too large.</exception>
    internal async Task<string> ReceiveAsync(long account, Stream file, CancellationToken cancel)
    {
        var received = await _files.ReceiveAsync(file, Limits.Backup, cancel) ?? throw new RuleException("Rule.BackupTooLarge", "File", Limits.Backup / 1024 / 1024);
        var token = RandomNumberGenerator.GetHexString(32, lowercase: true);
        var path = SentPath(account, token);
        File.Move(received.Path, path);
        File.SetLastWriteTimeUtc(path, _clock.GetUtcNow().UtcDateTime); // the hour counts from here
        return token;
    }

    /// <summary>A file that this person has sent.</summary>
    /// <exception cref="RuleException">It is gone: that was too long ago.</exception>
    /// <exception cref="NotFoundException">Nobody was ever given such a token.</exception>
    internal FileStream OpenSent(long account, string token)
    {
        if (!TokenPattern().IsMatch(token))
        {
            throw new NotFoundException();
        }

        var path = SentPath(account, token);
        return File.Exists(path) && File.GetLastWriteTimeUtc(path) > _clock.GetUtcNow().UtcDateTime - Waiting ? Reading(path) : throw new RuleException("Rule.BackupExpired", "File");
    }

    internal void DropSent(long account, string token) => File.Delete(SentPath(account, token));

    private static FileStream Reading(string path)
    {
        try
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, bufferSize: 64 * 1024);
        }
        catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new NotFoundException();
        }
    }

    /// <summary>The name comes from an address, so it is only taken when it can be one of this program.</summary>
    private string PathOf(string name) => NamePattern().IsMatch(name) ? Path.Combine(_folder, name) : throw new NotFoundException();

    private string SentPath(long account, string token) => Path.Combine(_temp, string.Create(CultureInfo.InvariantCulture, $"restore-{account}-{token}"));

    private static BackupLine? LineOf(FileInfo file) =>
        NamePattern().Match(file.Name) is { Success: true } match && DateTime.TryParseExact(match.Groups[1].Value, Pattern, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
            ? new BackupLine(file.Name, Enum.Parse<BackupOccasion>(match.Groups[2].Value, ignoreCase: true), at, file.Length) : null;

    [GeneratedRegex(@"\Amattransform-(\d{8}-\d{6})-(nightly|manual|before)-[a-z2-9]{4}\.json\z", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();

    [GeneratedRegex(@"\A[0-9a-f]{32}\z", RegexOptions.CultureInvariant)]
    private static partial Regex TokenPattern();
}
