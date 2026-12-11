using Core.Sounds;

// The sound test. On the cabinet, plays every stock sound with its name; "--wav DIR" writes each
// one to a WAV file instead, to listen to on a Mac; "--name X" plays just the sounds containing X;
// "--clean" uses the clean synth in place of the 1982 sound chip.
var all = Sfx.All();
var wav = Array.IndexOf(args, "--wav") is var w and >= 0 ? args[w + 1] : null;
var only = Array.IndexOf(args, "--name") is var o and >= 0 ? args[o + 1] : null;
// Sounds render through the AY-3-8910 model unless "--clean" asks for the clean synth.
if (args.Contains("--clean")) Sound.Style = SoundStyle.Clean;
if (only != null) all = all.Where(s => s.Name.Contains(only, StringComparison.OrdinalIgnoreCase)).ToList();

if (wav != null)
{
    Directory.CreateDirectory(wav);
    foreach (var s in all) WriteWav(Path.Combine(wav, s.Name.Replace(' ', '-') + ".wav"), s.Samples);
    Console.WriteLine($"Wrote {all.Count} sounds to {wav}");
    return;
}

foreach (var s in all)
{
    Console.WriteLine($"{s.Name} ({s.Seconds:0.00}s)");
    Sfx.Play(s);
    Thread.Sleep((int)(s.Seconds * 1000) + 350);
}
Console.WriteLine($"Played {all.Count} sounds through {Audio.Player ?? "nothing (no player found)"}");

static void WriteWav(string path, float[] samples)
{
    using var f = new BinaryWriter(File.Create(path));
    var bytes = samples.Length * 2;
    f.Write("RIFF"u8.ToArray()); f.Write(36 + bytes); f.Write("WAVEfmt "u8.ToArray());
    f.Write(16); f.Write((short)1); f.Write((short)1); f.Write(Sound.Rate); f.Write(Sound.Rate * 2); f.Write((short)2); f.Write((short)16);
    f.Write("data"u8.ToArray()); f.Write(bytes);
    foreach (var s in samples) f.Write((short)(Math.Clamp(s, -1f, 1f) * 32767));
}
