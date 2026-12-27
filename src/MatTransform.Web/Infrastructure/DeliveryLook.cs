using MatTransform.Core.Deliveries;

namespace MatTransform.Web.Infrastructure;

/// <summary>How a state looks everywhere: its word, its icon and the classes with its colour.</summary>
public sealed record DeliveryLook(string Text, string Icon, string Pill, string Tile)
{
    public static DeliveryLook Of(DeliveryState state) => state switch
    {
        DeliveryState.Reading => new(PageTexts.Get("State.Reading"), "clock", "mat-pill--info", "mat-item__tile--info"),
        DeliveryState.Unreadable => new(PageTexts.Get("State.Unreadable"), "x-circle", "mat-pill--error", "mat-item__tile--error"),
        DeliveryState.Failed => new(PageTexts.Get("State.Failed"), "alert", "mat-pill--error", "mat-item__tile--error"),
        DeliveryState.Drafting => new(PageTexts.Get("State.Drafting"), "edit", "mat-pill--info", "mat-item__tile--info"),
        _ => new(PageTexts.Get("State.Choosing"), "table", "mat-pill--warn", "mat-item__tile--warn"),
    };
}
