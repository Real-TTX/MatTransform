using System.Text.RegularExpressions;
using MatTransform.Core.Deliveries;
using MatTransform.Engine.Reading;
using MatTransform.Infrastructure.Files;

namespace MatTransform.Infrastructure.Workbench;

/// <summary>What the person at the workbench has to know about a file that does not open.</summary>
internal static class CountFailure
{
    /// <returns>Nothing when it is no fault of the file or its settings.</returns>
    public static DeliveryReason? Of(Exception error) => error switch
    {
        ReadException read => DeliveryReason.Of(read),
        UnreadableException unreadable => new DeliveryReason(unreadable.Trouble),
        RegexMatchTimeoutException or OperationCanceledException => new DeliveryReason(FileTrouble.TooSlow),
        _ => null,
    };
}
