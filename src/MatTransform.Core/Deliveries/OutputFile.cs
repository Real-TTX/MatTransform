namespace MatTransform.Core.Deliveries;

/// <summary>What a file is that MatTransform has written. The numbers are stored.</summary>
public enum OutputFileKind
{
    Output = 0,

    /// <summary>The rows with an error, see <see cref="HeldBackCsv"/>.</summary>
    HeldBack = 1,
}

/// <summary>A file that was written for a delivery. It stays until the same output is written anew.</summary>
public class OutputFile
{
    public long Id { get; set; }

    /// <summary>The calculation it belongs to. A file that stays when others are written anew goes over to theirs.</summary>
    public long RunId { get; set; }
    public OutputFileKind Kind { get; set; }

    /// <summary>The output it was made for.</summary>
    public string? OutputKey { get; set; }

    /// <summary>What the output was called then.</summary>
    public string Name { get; set; } = "";

    /// <summary>What it is called when somebody downloads it.</summary>
    public string FileName { get; set; } = "";

    /// <summary>What it is called on the disk: letters of this program, never something that a person has typed.</summary>
    public string StoredAs { get; set; } = "";
    public long Size { get; set; }
    public string Sha256 { get; set; } = "";
    public int Rows { get; set; }

    public DateTime WrittenAt { get; set; }

    /// <summary>Characters that the file cannot hold and that were replaced.</summary>
    public string? ChangedCharacters { get; set; }

    /// <summary>Cells with a sign in front, so that no spreadsheet runs them as a formula.</summary>
    public int Guarded { get; set; }
}
