using Core.Sounds;

namespace MetroRush;

// A short whoosh for a passing train and a horn for one coming at you, through the arcade's mixer. The cabinet is mono, so the two
// sides differ in pitch instead of in which speaker they come from.
internal sealed class MetroAudio : IDisposable
{
    private static readonly Sound PassSound = MakePass(), HornSound = MakeHorn();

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

    // Two-tone horn of a train coming down the line: a falling minor third with a soft attack.
    private static Sound MakeHorn()
    {
        const int frames = Sound.Rate * 7 / 10;
        var samples = new float[frames];
        for (var i = 0; i < frames; i++)
        {
            var t = (double)i / Sound.Rate;
            var env = Math.Min(1, t * 20) * Math.Min(1, (0.7 - t) * 6);
            var f = t < 0.32 ? 330.0 : 277.0;
            var phase = 2 * Math.PI * f * t;
            samples[i] = (float)(0.22 * env * (Math.Sin(phase) + 0.5 * Math.Sin(2 * phase) + 0.25 * Math.Sin(3 * phase)));
        }
        return Sound.FromSamples("metro horn", samples);
    }

    internal void Horn() => Sfx.Play(HornSound, 0.7f);

    internal void Pass(int side) => Sfx.Play(PassSound, pitch: side < 0 ? 0.94f : 1.06f);

    public void Dispose()
    {
    }
}
