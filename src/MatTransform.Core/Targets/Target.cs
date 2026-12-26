using MatTransform.Core.Common;
using MatTransform.Core.Documents;
using MatTransform.Engine.Writing;

namespace MatTransform.Core.Targets;

/// <summary>What the lists of all suppliers are turned into: the fields, the words by which their columns are found, and the files that come out.</summary>
public class Target : AuditableEntity
{
    public string Key { get; set; } = Keys.New();
    public string Name { get; set; } = "";
    public string NameKey { get; set; } = "";

    /// <summary>What a file calls the whole.</summary>
    public string TechnicalName { get; set; } = "";
    public string? Description { get; set; }
    public FieldList Fields { get; set; } = FieldList.Empty;
    public WordList Words { get; set; } = WordList.New;

    /// <summary>In which way the two documents are written, see <see cref="EngineJson.Format"/>.</summary>
    public int Format { get; set; } = EngineJson.Format;

    /// <summary>What the form of the target itself carries along. Its fields and words have forms of their own.</summary>
    public string SeenDetails() => EngineJson.HashOf(new { Name, TechnicalName, Description });
}

/// <summary>A file that comes out of a target.</summary>
public class TargetOutput : AuditableEntity
{
    public long TargetId { get; set; }
    public string Key { get; set; } = Keys.New();
    public string Name { get; set; } = "";
    public string NameKey { get; set; } = "";
    public string? Description { get; set; }

    /// <summary>The order in the list.</summary>
    public int Place { get; set; }
    public Output Content { get; set; } = new("", new CsvFormat());
    public int Format { get; set; } = EngineJson.Format;

    /// <summary>What the form of the output carries along. Another place in the list is no change of it.</summary>
    public string Seen() => EngineJson.HashOf(new { Name, Description, Content });
}
