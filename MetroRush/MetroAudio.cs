using SharpAudio;

namespace MetroRush;

// Two short precomputed stereo swishes place a passing train on the side it left.
internal sealed class MetroAudio : IDisposable
{
    private readonly AudioEngine engine;
    private readonly AudioSource source;
    private readonly List<AudioBuffer> sounds = new();

    private MetroAudio(AudioEngine engine)
    {
        this.engine = engine;
        source = engine.CreateSource();
    }

    internal static MetroAudio? Open()
    {
        MetroAudio? audio = null;
        AudioEngine? engine = null;
        try
        {
            engine = AudioEngine.CreateDefault();
            if (engine == null) return null;
            audio = new MetroAudio(engine);
            audio.AddPass(true);
            audio.AddPass(false);
            return audio;
        }
        catch (Exception e)
        {
            if (audio != null) audio.Dispose();
            else engine?.Dispose();
            Console.WriteLine($"Metro Rush sound unavailable: {e.Message}");
            return null;
        }
    }

    private void AddPass(bool left)
    {
        const int rate = 22050, frames = rate / 3;
        var samples = new short[frames * 2];
        var noise = new Random(312);
        double rumble = 0;
        for (int i = 0; i < frames; i++)
        {
            double t = (double)i / frames;
            rumble += (noise.NextDouble() * 2 - 1 - rumble) * (0.34 - 0.24 * t);
            double sample = 19000 * Math.Sin(Math.PI * t) * (1 - t) * rumble;
            samples[i * 2] = (short)(sample * (left ? 1 : 0.28));
            samples[i * 2 + 1] = (short)(sample * (left ? 0.28 : 1));
        }
        var buffer = engine.CreateBuffer();
        sounds.Add(buffer);
        buffer.BufferData(samples, new AudioFormat { SampleRate = rate, Channels = 2, BitsPerSample = 16 });
    }

    internal void Pass(int side)
    {
        source.Stop();
        source.Flush();
        source.QueueBuffer(sounds[side < 0 ? 0 : 1]);
        source.Play();
    }

    public void Dispose()
    {
        source.Dispose();
        foreach (var sound in sounds) sound.Dispose();
        engine.Dispose();
    }
}
