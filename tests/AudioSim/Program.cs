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
Directory.Delete(dir, true);
Console.WriteLine(failed == 0 ? "All audio checks passed." : $"{failed} audio check(s) FAILED.");
return failed == 0 ? 0 : 1;
