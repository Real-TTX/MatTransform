using System.Security.Cryptography;

namespace MatTransform.Infrastructure.Files;

/// <summary>The disk has no more room for what is being written.</summary>
internal sealed class DiskFullException() : IOException("There is no more room on the disk.");

/// <summary>A file that is being written and belongs to nothing yet. It counts its bytes and takes its fingerprint on the way. Whoever does not keep it leaves nothing behind.</summary>
internal sealed class StagedFile : Stream
{
    /// <summary>So often it looks whether there is still room.</summary>
    private const long Piece = 32 * 1024 * 1024;

    private readonly FileStream _file;
    private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private readonly Func<bool> _hasRoom;
    private long _size;
    private long _checked;

    /// <param name="hasRoom">Whether the disk still takes something.</param>
    public StagedFile(string path, Func<bool> hasRoom)
    {
        (Path, _hasRoom) = (path, hasRoom);
        _file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 128 * 1024);
    }

    public string Path { get; }

    /// <summary>The fingerprint, once the file is finished.</summary>
    public string Sha256 { get; private set; } = "";

    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => _size;

    public override long Position
    {
        get => _size;
        set => throw new NotSupportedException();
    }

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    /// <exception cref="DiskFullException">There is no room for it.</exception>
    public override void Write(ReadOnlySpan<byte> buffer)
    {
        if (_size >= _checked)
        {
            _checked = _size + Piece;
            if (!_hasRoom())
            {
                throw new DiskFullException();
            }
        }

        _hash.AppendData(buffer);
        _file.Write(buffer);
        _size += buffer.Length;
    }

    /// <summary>Writes everything down to the disk itself: after a power cut the database must not know a file that is empty.</summary>
    public void Finish()
    {
        Sha256 = Convert.ToHexStringLower(_hash.GetHashAndReset());
        _file.Flush(flushToDisk: true);
        _file.Dispose();
    }

    public override void Flush() => _file.Flush();

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _file.Dispose();
            _hash.Dispose();
            File.Delete(Path); // not there any more when somebody has kept it
        }

        base.Dispose(disposing);
    }
}
