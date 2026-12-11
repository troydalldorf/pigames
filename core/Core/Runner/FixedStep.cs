namespace Core.Runner;

/// <summary>
/// Paces a game that moves a fixed amount per Update: given the time each frame took, says how many
/// Updates are due so the game gets <see cref="StepsPerSecond"/> of them whatever the frame rate. After a
/// stall it catches up at most <see cref="MaxCatchUp"/> steps, so a game never lurches forward.
/// </summary>
public sealed class FixedStep
{
    public const int MaxCatchUp = 4;
    private double owed;

    public FixedStep(double stepsPerSecond) => StepsPerSecond = stepsPerSecond;

    public double StepsPerSecond { get; }

    /// <summary>The steps due after <paramref name="seconds"/> more have passed.</summary>
    public int Due(double seconds)
    {
        owed = Math.Min(owed + Math.Max(0, seconds) * StepsPerSecond, MaxCatchUp);
        var due = (int)owed;
        owed -= due;
        return due;
    }

    /// <summary>Forgets time owed (after a pause), so it isn't caught up in a burst.</summary>
    public void Reset() => owed = 0;
}
