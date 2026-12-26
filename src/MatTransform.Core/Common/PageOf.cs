namespace MatTransform.Core.Common;

/// <summary>One page of a list that is too long to show at once.</summary>
public sealed record PageOf<T>(IReadOnlyList<T> Rows, int Page, int Size, int Total)
{
    /// <summary>The nearest page there is; an address with a wrong number shows the last one.</summary>
    public static int Nearest(int page, int size, int total) => Math.Clamp(page, 1, Math.Max(1, (total + size - 1) / size));
}
