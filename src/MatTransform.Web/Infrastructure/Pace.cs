using System.Diagnostics;

namespace MatTransform.Web.Infrastructure;

/// <summary>Lets every refused sign-in take equally long, so that the time does not say whether an address exists.</summary>
public readonly record struct Pace(long Started)
{
    private static readonly TimeSpan Length = TimeSpan.FromMilliseconds(600);

    public static Pace Start() => new(Stopwatch.GetTimestamp());

    public Task EndAsync(CancellationToken cancel = default) =>
        Length - Stopwatch.GetElapsedTime(Started) is { Ticks: > 0 } rest ? Task.Delay(rest, cancel) : Task.CompletedTask;
}
