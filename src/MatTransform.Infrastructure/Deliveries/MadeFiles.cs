using MatTransform.Core;
using MatTransform.Core.Common;
using MatTransform.Core.Deliveries;
using MatTransform.Engine.Writing;
using MatTransform.Infrastructure.Files;

namespace MatTransform.Infrastructure.Deliveries;

/// <summary>The files of one calculation until all of them are there. Then the delivery gets them together, or none.</summary>
internal sealed class MadeFiles(FileStore store, long delivery) : IDisposable
{
    private readonly List<(StagedFile Content, OutputFile File)> _files = [];
    private readonly List<string> _kept = [];

    public IReadOnlyList<OutputFile> Files => [.. _files.Select(one => one.File)];

    /// <summary>Begins a file.</summary>
    public StagedFile Add(OutputFile file)
    {
        var content = store.Stage();
        _files.Add((content, file));
        return content;
    }

    /// <summary>A name that no other file has, so that two of them can lie in one folder.</summary>
    public string Unique(string name)
    {
        var (stem, ending) = (Path.GetFileNameWithoutExtension(name), Path.GetExtension(name));
        return Enumerable.Range(2, _files.Count + 1).Select(number => $"{stem} ({number}){ending}").Prepend(name).First(one => !_files.Exists(other => NameKey.Same(other.File.FileName, one)));
    }

    /// <summary>Nothing goes out after all.</summary>
    public void Drop()
    {
        foreach (var (content, _) in _files)
        {
            content.Dispose();
        }

        _files.Clear();
    }

    /// <summary>Notes what the engine says about a file.</summary>
    public void Note(StagedFile content, WriteResult written)
    {
        var file = _files.Find(one => one.Content == content).File;
        (file.Rows, file.Guarded) = (written.Rows, written.GuardedCells);
        file.ChangedCharacters = written.ChangedCharacters.Count == 0 ? null : string.Concat(written.ChangedCharacters.Take(Limits.Word / 2).Select(sign => sign.ToString()));
    }

    /// <summary>Puts all files to the delivery. The names on the disk are new ones, so nothing is written over.</summary>
    public void Keep()
    {
        foreach (var (content, file) in _files)
        {
            content.Finish();
            (file.Size, file.Sha256) = (content.Length, content.Sha256);
            file.StoredAs = store.Keep(content, delivery);
            _kept.Add(file.StoredAs);
        }
    }

    /// <summary>From now on they stay, whatever happens: the database may know them already.</summary>
    public void Release() => _kept.Clear();

    public void Dispose()
    {
        Drop();
        store.Delete(delivery, _kept);
    }
}
