using MatTransform.Core;
using MatTransform.Core.Deliveries;
using MatTransform.Engine.Writing;
using MatTransform.Infrastructure.Files;

namespace MatTransform.Infrastructure.Deliveries;

/// <summary>The files of one calculation until all of them are there. Then the delivery gets them together, or none.</summary>
/// <param name="owner">Who writes them, see <see cref="FileStore.Stage"/>.</param>
internal sealed class MadeFiles(FileStore store, long delivery, string owner) : IDisposable
{
    private readonly List<(StagedFile Content, OutputFile File)> _files = [];
    private readonly List<string> _kept = [];
    private readonly List<string> _names = [];

    public IReadOnlyList<OutputFile> Files => [.. _files.Select(one => one.File)];

    /// <summary>Whether something can go out.</summary>
    public bool HasOutput => _files.Exists(one => one.File.Kind == OutputFileKind.Output);

    /// <summary>These files stay, so their names are taken.</summary>
    public void Reserve(IEnumerable<string> names) => _names.AddRange(names);

    /// <summary>Begins a file. When its name is taken it gets another one: all files of a delivery can lie in one folder.</summary>
    public StagedFile Add(OutputFile file)
    {
        var content = store.Stage(owner);
        _files.Add((content, file));
        file.FileName = OutputNames.Free(file.FileName, _names);
        _names.Add(file.FileName);
        return content;
    }

    /// <summary>Nothing goes out after all. The rows that stay out can still be read.</summary>
    public void DropOutputs() => Drop(file => file.Kind == OutputFileKind.Output);

    public void Drop() => Drop(_ => true);

    /// <summary>Notes what the engine says about a file.</summary>
    public void Note(StagedFile content, WriteResult written)
    {
        var file = _files.Find(one => one.Content == content).File;
        (file.Rows, file.Guarded) = (written.Rows, written.GuardedCells);
        file.ChangedCharacters = written.ChangedCharacters.Count == 0 ? null : string.Concat(written.ChangedCharacters.Take(Limits.Word / 2).Select(sign => sign.ToString()));
    }

    /// <summary>Puts all files to the delivery. The names on the disk are new ones, so nothing is written over.</summary>
    public void Keep(DateTime now)
    {
        foreach (var (content, file) in _files)
        {
            content.Finish();
            (file.Size, file.Sha256, file.WrittenAt) = (content.Length, content.Sha256, now);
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

    private void Drop(Predicate<OutputFile> which)
    {
        foreach (var (content, _) in _files.Where(one => which(one.File)))
        {
            content.Dispose();
        }

        _files.RemoveAll(one => which(one.File));
    }
}
