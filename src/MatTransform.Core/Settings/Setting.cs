namespace MatTransform.Core.Settings;

/// <summary>What holds for the whole installation. The table has exactly one row.</summary>
public class Setting
{
    /// <summary>The number of the one row.</summary>
    public const int Only = 1;

    /// <summary>What can be chosen for <see cref="KeepDeliveries"/>.</summary>
    public static readonly IReadOnlyList<int> KeepChoices = [10, 50, 100, 0];

    public int Id { get; set; } = Only;

    /// <summary>The folder with the files carries the same number, so that nobody joins it with another database.</summary>
    public Guid? Installation { get; set; }

    /// <summary>The address for links in mails, for example https://prices.example.com.</summary>
    public string? PublicUrl { get; set; }

    /// <summary>The mail server as JSON, its password encrypted.</summary>
    public string? Mail { get; set; }

    /// <summary>How many finished deliveries stay for each supplier; 0 keeps all.</summary>
    public int KeepDeliveries { get; set; } = 50;

    /// <summary>The sample target has been made. It is not made again when somebody has deleted it.</summary>
    public bool Seeded { get; set; }

    public uint Version { get; set; }
}
