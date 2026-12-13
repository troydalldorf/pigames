namespace PacificWings.Bits;

/// <summary>
/// The cloud layer, which drifts down faster than the sea (it's nearer). High planes fly above it
/// and low planes below it. In the typhoon a second, denser storm layer sits at cruising height.
/// </summary>
internal sealed class Clouds
{
    private readonly Dictionary<int, float[]> cache = new();
    private float scroll;

    public void Update(int direction) => scroll += 0.85f * direction;

    /// <summary>Cloud density 0..1 at a screen pixel.</summary>
    public float At(int x, int y) => x < -8 || x > 71 ? 0 : Row(y)[x + 8];

    /// <summary>One screen row of density, indexed by x + 8 (x from -8 to 71).</summary>
    public float[] Row(int y)
    {
        var row = (int)MathF.Floor(y - scroll);
        if (!cache.TryGetValue(row, out var r))
        {
            if (cache.Count > 400) cache.Clear();
            r = new float[80];
            for (int i = 0; i < 80; i++) r[i] = Noise.Fbm((i - 8) * 0.045f, row * 0.045f + 100);
            cache[row] = r;
        }
        return r;
    }

    public static float Threshold(SectorStyle style) => style switch
    {
        SectorStyle.Midway => 0.68f, SectorStyle.Coral => 0.72f, SectorStyle.Typhoon => 0.54f, SectorStyle.Atoll => 9f,
        SectorStyle.Convoy => 0.75f, SectorStyle.Ember => 0.62f, _ => 0.66f
    };

    /// <summary>Is a high plane at (x, y) inside storm cloud?</summary>
    public bool Storm(int x, int y) => At(x, y) > Threshold(SectorStyle.Typhoon) - 0.04f;
}
