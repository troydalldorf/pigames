namespace Shatterbelt.Bits;

public enum Special { None, Volatile, Mother, Well, Eclipse }

/// <summary>
/// The run: sixteen sectors to a cycle, then round again about 15% faster. Most are a belt that grows
/// in size, speed and mix; every fourth changes the rules (volatile field, mother rock, gravity well,
/// eclipse).
/// </summary>
public sealed record Sector(int Number, Special Special, float Speed, int Big, int Ice, int Iron, int Volt, int Gems, int Cycle)
{
    public static Sector Get(int number)
    {
        var cycle = (number - 1) / 16;
        var k = (number - 1) % 16 + 1;
        var speed = (1 + 0.04f * (k - 1)) * MathF.Pow(1.15f, cycle);
        var special = k % 4 == 0 ? (Special)(k / 4) : Special.None;
        var big = Math.Min(3 + (k - 1) / 4 + cycle, 6);
        var ice = k >= 2 ? 1 + k / 7 : 0;
        var iron = k >= 5 ? 1 + k / 10 + (special == Special.Eclipse ? 1 : 0) : 0;
        var volt = k >= 6 ? 1 : 0;
        switch (special)
        {
            case Special.Volatile: return new Sector(number, special, speed, 2, 0, 0, 6 + 2 * cycle, 1, cycle);
            case Special.Mother: return new Sector(number, special, speed, 0, 0, 0, 0, 0, cycle);
            case Special.Well: big = Math.Min(big, 4); break;
        }
        return new Sector(number, special, speed, big, ice, iron, volt, 1, cycle);
    }

    public string Name => Special switch
    {
        Special.Volatile => "VOLATILE",
        Special.Mother => "MOTHER ROCK",
        Special.Well => "GRAVITY WELL",
        Special.Eclipse => "ECLIPSE",
        _ => "",
    };
}
