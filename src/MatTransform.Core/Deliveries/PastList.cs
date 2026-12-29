namespace MatTransform.Core.Deliveries;

/// <summary>What stays of a list whose delivery was deleted because it was old: when the same file comes once more, somebody hears that its prices are from back then.</summary>
public class PastList
{
    public long Id { get; set; }
    public long ProfileId { get; set; }

    /// <summary>See <see cref="Delivery.Sha256"/>.</summary>
    public string Sha256 { get; set; } = "";

    /// <summary>See <see cref="DeliveryRun.Prices"/>.</summary>
    public string Prices { get; set; } = "";

    /// <summary>When it went out last.</summary>
    public DateTime At { get; set; }
}
