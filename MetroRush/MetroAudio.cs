using Core.Sounds;

namespace MetroRush;

// A short whoosh for a passing train, through the arcade's mixer. The cabinet is mono, so the two
// sides differ in pitch instead of in which speaker they come from.
internal sealed class MetroAudio : IDisposable
{
    private static readonly Sound PassSound = MakePass();

    internal static MetroAudio? Open() => new();

    private static Sound MakePass()
    {
        const int frames = Sound.Rate / 3;
        var samples = new float[frames];
        var noise = new Random(312);
        double rumble = 0;
        for (var i = 0; i < frames; i++)
        {
            var t = (double)i / frames;
            rumble += (noise.NextDouble() * 2 - 1 - rumble) * (0.34 - 0.24 * t);
            samples[i] = (float)(0.58 * Math.Sin(Math.PI * t) * (1 - t) * rumble);
        }
        return Sound.FromSamples("metro pass", samples);
    }

    internal void Pass(int side) => Sfx.Play(PassSound, pitch: side < 0 ? 0.94f : 1.06f);

    public void Dispose()
    {
    }
}
