using System.Diagnostics;
using Core.Sounds;

// Checks the mixer end to end: sounds go through a real player process (here `cat` into a file,
// standing in for pacat), arrive at the right rate, mix, stay under full scale, and stop streaming
// when it goes quiet. Run with DOTNET_ROLL_FORWARD=Major on a Mac.
var failed = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failed++;
}

var dir = Path.Combine(Path.GetTempPath(), $"audiosim-{Guid.NewGuid():N}");
Directory.CreateDirectory(dir);
var raw = Path.Combine(dir, "out.raw");
Environment.SetEnvironmentVariable("ARCADE_AUDIO_CMD", $"sh -c \"cat > {raw}\"");
Environment.SetEnvironmentVariable("ARCADE_AUDIO", null);
Audio.Volume = 1;

short[] Read() => File.Exists(raw) ? ToShorts(File.ReadAllBytes(raw)) : Array.Empty<short>();
static short[] ToShorts(byte[] b) { var s = new short[b.Length / 2]; Buffer.BlockCopy(b, 0, s, 0, s.Length * 2); return s; }

// One sound: streaming starts, runs about in real time, then stops once it's quiet.
var clock = Stopwatch.StartNew();
Sfx.Play(Sfx.Coin);
Thread.Sleep(400);
Check(Audio.Player == "sh", $"the mixer starts the player ({Audio.Player})");
Thread.Sleep(1250);
var first = Read();
var seconds = first.Length / (double)Sound.Rate;
Check(seconds > Sfx.Coin.Seconds && seconds < Sfx.Coin.Seconds + 0.6,
    $"it streams the sound plus a short quiet tail, then stops ({seconds:0.00}s written for a {Sfx.Coin.Seconds:0.00}s sound, in {clock.Elapsed.TotalSeconds:0.0}s)");
var peak = first.Max(s => Math.Abs((int)s)) / 32767.0;
Check(peak > 0.1 && peak < 0.3, $"at its own level ({peak:0.00})");

// Paced to real time: a long run of sounds writes about as many seconds as pass.
var before = Read().Length;
clock.Restart();
for (var i = 0; i < 20; i++)
{
    Sfx.Play(Sfx.Bounce, pitch: 1 + i * 0.03f);
    Thread.Sleep(100);
}
var elapsed = clock.Elapsed.TotalSeconds;
Thread.Sleep(100);
var written = (Read().Length - before) / (double)Sound.Rate;
Check(Math.Abs(written - elapsed) < 0.25, $"it keeps pace with the clock ({written:0.00}s of sound in {elapsed:0.00}s)");

// A pile-up is limited, not clipped, and the same sound can't stack past three.
before = Read().Length;
for (var i = 0; i < 30; i++) Sfx.Play(i % 2 == 0 ? Sfx.BigExplosion : Sfx.Crash, gain: 2);
Thread.Sleep(1500);
var pile = Read()[before..];
var loud = pile.Max(s => Math.Abs((int)s)) / 32767.0;
var clipped = pile.Count(s => Math.Abs((int)s) >= 32767);
Check(loud > 0.6 && clipped == 0, $"thirty explosions at once are loud but never clip (peak {loud:0.00}, {clipped} clipped samples)");

// Volume 0 plays nothing; StopAll cuts a long sound short.
Audio.Volume = 0;
before = Read().Length;
Sfx.Play(Sfx.Arcade.HighScore);
Thread.Sleep(400);
Check(Read().Length == before, "at volume 0 nothing is streamed");
Audio.Volume = 1;
before = Read().Length;
Sfx.Play(Sfx.Arcade.HighScore);
Thread.Sleep(200);
Audio.StopAll();
Thread.Sleep(900);
var cut = (Read().Length - before) / (double)Sound.Rate;
Check(cut < 0.7, $"StopAll cuts a {Sfx.Arcade.HighScore.Seconds:0.0}s jingle short ({cut:0.00}s streamed)");

Check(Audio.PlayCount("coin") == 1 && Audio.PlayCount("bounce") == 20, "plays are counted by name");

// The 1982 chip style (the default): every sound renders again through the AY-3-8910 model, at the same length.
var cleanCoin = Sfx.Coin.Render(SoundStyle.Clean);
Sound.Style = SoundStyle.Chip;
var chipCoin = Sfx.Coin.Samples;
Check(chipCoin.Length == cleanCoin.Length && !chipCoin.SequenceEqual(cleanCoin), "the chip style re-renders a sound at the same length");
Check(Math.Abs(Ay8910.TonePlayed(1319) - 1316.0) < 0.5 && Math.Abs(Ay8910.TonePlayed(4186) - 4143) < 1,
    $"pitch comes from the chip's clock divider, so high notes land off true ({Ay8910.TonePlayed(4186):0} Hz for C8)");
Check(Ay8910.Level(1) == 15 && Ay8910.Level(0.001) == 0 && Enumerable.Range(1, 100).Select(i => Ay8910.Level(i / 100.0)).Distinct().Count() <= 16,
    "volume only has the chip's 16 steps");
before = Read().Length;
Sfx.Play(Sfx.Coin);
Thread.Sleep(900);
var chipped = Read()[before..];
var chipPeak = chipped.Length == 0 ? 0 : chipped.Max(s => Math.Abs((int)s)) / 32767.0;
Check(chipPeak > 0.1 && chipPeak < 0.3, $"and plays through the mixer at about the same level ({chipPeak:0.00})");
Sound.Style = SoundStyle.Chip;

// Music follows the game's clock. The track is a ramp, so each sample says where in the track it's from.
{
    var ramp = Sound.FromSamples("ramp", Enumerable.Range(0, Sound.Rate * 20).Select(i => 0.1f + i / (Sound.Rate * 20f) * 0.4f).ToArray());
    double At(short s) => (s / 32767.0 - 0.1) / 0.4 * 20;
    void Run(double from, int ms) { var t = Stopwatch.StartNew(); while (t.ElapsedMilliseconds < ms) { Audio.Music(ramp, from + t.Elapsed.TotalSeconds); Thread.Sleep(45); } }
    before = Read().Length;
    Run(0, 2000);
    var playing = Read()[before..];
    Check(playing.Length > Sound.Rate * 1.8 && Math.Abs(At(playing[^1]) - 2.05) < 0.15, $"music keeps to the game's clock ({At(playing[^1]):0.00}s in after 2s of uneven frames)");
    // A hole or a hop shows as a step bigger than the ramp and rounding make.
    var hops = Enumerable.Range(Sound.Rate / 2, playing.Length - Sound.Rate / 2 - 1).Count(i => Math.Abs(playing[i + 1] - playing[i]) > 20);
    Check(hops == 0, $"without hops or gaps ({hops})");
    Thread.Sleep(900);
    var paused = Read().Length;
    Thread.Sleep(400);
    Check(Read().Length == paused, "it stops by itself when the game pauses");
    Run(2, 600);
    Check(Math.Abs(At(Read()[^1]) - 2.65) < 0.15, $"and picks up where the game does ({At(Read()[^1]):0.00}s)");
    Run(10, 400);
    Check(Math.Abs(At(Read()[^1]) - 10.45) < 0.15, $"a big jump in the game's clock moves the music too ({At(Read()[^1]):0.00}s)");
    // Looping: two seconds of steady level, so any seam shows as a dip. Then a loud effect ducks it.
    Thread.Sleep(900);
    var flat = Sound.FromSamples("flat", Enumerable.Repeat(0.15f, Sound.Rate).ToArray());
    before = Read().Length;
    var loopClock = Stopwatch.StartNew();
    while (loopClock.ElapsedMilliseconds < 2500) { Audio.Music(flat, loopClock.Elapsed.TotalSeconds, loop: true); Thread.Sleep(30); }
    var round = Read()[(before + 2048)..];
    Check(round.Length > Sound.Rate * 2 && round.Min() > 0.149 * 32767, $"a loop goes round without a seam (lowest {round.Min() / 32767.0:0.000} of 0.150)");
    before = Read().Length;
    Audio.Play(Sound.FromSamples("thud", Enumerable.Range(0, 6000).Select(i => i % 2 == 0 ? 0.7f : -0.7f).ToArray()));
    loopClock.Restart();
    while (loopClock.ElapsedMilliseconds < 1000) { Audio.Music(flat, 2.5 + loopClock.Elapsed.TotalSeconds, loop: true); Thread.Sleep(30); }
    var after = Read()[before..];
    var during = Enumerable.Range(1500, 2000).Average(i => (after[i * 2] + after[i * 2 + 1]) / 2.0) / 32767;
    Check(during < 0.11 && Math.Abs(after[^1] / 32767.0 - 0.15) < 0.01, $"a loud effect pushes the music down, then it comes back ({during:0.000}, then {after[^1] / 32767.0:0.000})");
}
Directory.Delete(dir, true);
Console.WriteLine(failed == 0 ? "All audio checks passed." : $"{failed} audio check(s) FAILED.");
return failed == 0 ? 0 : 1;
