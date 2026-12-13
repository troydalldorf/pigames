using Core.Sounds;

namespace PacificWings.Bits;

/// <summary>
/// A transport in the convoy you escort. It sails up the screen with you, swaying a little, and
/// sinks after three bombs or torpedo boats (each does two of its six).
/// </summary>
internal sealed class Friendly
{
    public const int Strength = 6;
    private readonly float homeX, homeY;
    private int tick;

    public Friendly(float x, float y) => (homeX, homeY, X, Y) = (x, y, x, y);

    public float X { get; private set; }
    public float Y { get; private set; }
    public int Health { get; private set; } = Strength;
    public bool Sunk => Health <= 0;
    public int Flash { get; private set; }
    /// <summary>Steps since it went down, for the sinking animation.</summary>
    public int SunkFor { get; private set; }
    public int Tick => tick;

    public void Update()
    {
        tick++;
        if (Flash > 0) Flash--;
        if (Sunk)
        {
            SunkFor++;
            return;
        }
        X = homeX + 2.5f * MathF.Sin(tick / 90f + homeY);
        Y = homeY + 1.5f * MathF.Sin(tick / 130f + homeX);
    }

    public bool Covers(int x, int y) => !Sunk && MathF.Abs(x - X) <= 2.5f && MathF.Abs(y - Y) <= 5;

    /// <summary>For sims: damage taken, by cause.</summary>
    public static readonly Dictionary<string, int> Log = new();

    public void Damage(int amount, string cause = "")
    {
        Log[cause] = Log.GetValueOrDefault(cause) + amount;
        if (Sunk) return;
        Health = Math.Max(0, Health - amount);
        Flash = 6;
        Sfx.PlayVaried(Sunk ? Sfx.BigExplosion : Sfx.Crash, 0.6f);
    }
}
