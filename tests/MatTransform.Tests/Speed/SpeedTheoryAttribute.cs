namespace MatTransform.Tests.Speed;

/// <summary>A measurement. It takes long and says something only on a quiet machine, so it runs when <c>MATTRANSFORM_SPEED</c> is 1 and is skipped otherwise.</summary>
public sealed class SpeedTheoryAttribute : TheoryAttribute
{
    public SpeedTheoryAttribute() => Skip = Environment.GetEnvironmentVariable("MATTRANSFORM_SPEED") == "1" ? null : "MATTRANSFORM_SPEED is not 1.";
}
