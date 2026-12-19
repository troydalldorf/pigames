// Checks the games' looping music without playing it: DOTNET_ROLL_FORWARD=Major dotnet run --project tests/MusicSim
// MUSIC_WAV=<dir> also saves every version of every song to listen to.
using System.Diagnostics;
using Blitz;
using Breakaway;
using Breakout;
using Brinepop;
using Core.Sounds;
using Delvebound;
using Emberhold;
using HotPass;
using Jaywalker;
using Kartwheel;
using Lanternfall;
using LaserLab;
using MetroRush;
using Minesweeper;
using PacificWings;
using Pong;
using Rivetrun;
using Round42;
using Shunt;
using SpikeRush;
using Stacker;
using Starfall;
using Stormhold;
using Sunstrike;
using Swarmfall;
using Tetris;
using Topple;
using Turnover;
using WreckingRun;

var wavDir = Environment.GetEnvironmentVariable("MUSIC_WAV");
Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off");
var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

var songs = new List<Song> { SwarmfallMusic.Waves, SwarmfallMusic.Boss, BreakoutMusic.Boss, TetrisMusic.Korobeiniki, SunstrikeMusic.Boss, SunstrikeMusic.Landing, MetroMusic.Groove };
songs.AddRange(BreakoutMusic.Worlds);
songs.AddRange(SunstrikeMusic.StageSongs);
songs.AddRange(new[] { Round42Music.Rounds, Round42Music.Boss, StormholdMusic.Castle, StormholdMusic.Stormbreak, PacificWingsMusic.Boss, PacificWingsMusic.Home, JaywalkerMusic.Rag });
songs.AddRange(LanternfallMusic.Depths);
songs.AddRange(BreakawayMusic.Tracks);
songs.AddRange(PacificWingsMusic.Sectors);
songs.AddRange(new[] { KartwheelMusic.Sunny, KartwheelMusic.Seaside, KartwheelMusic.Storm, KartwheelMusic.Night, ToppleMusic.Stomp, WreckingRunMusic.Convoy, RivetrunMusic.Sprint, HotPassMusic.Polka, PulsePongMusic.Rally });
songs.AddRange(new[] { StarfallMusic.Boss, EmberholdMusic.Boss, DelveboundMusic.Camp, DelveboundMusic.Delve, DelveboundMusic.Bell });
songs.AddRange(StarfallMusic.Sectors);
songs.AddRange(BrinepopMusic.Grottoes);
songs.AddRange(EmberholdMusic.Stages);
songs.AddRange(new[] { MinesweeperMusic.Footsteps, SpikeRushMusic.Rush, BlitzMusic.March, StackerMusic.Climb });
songs.AddRange(TurnoverMusic.Kitchens);
songs.AddRange(ShuntMusic.Yards);
songs.AddRange(LaserLabMusic.All);

foreach (var song in songs)
{
    // Notes on beats one and three should mostly belong to the bar's chord (or be a major chord's seventh), or the tune clashes with the band.
    var strong = song.Lead.Where(n => n.Beat % 2 == 0).ToList();
    var fits = strong.Count(n => Fits(song.Chords[(int)n.Beat / 4], n.Midi));
    Check(fits >= strong.Count * 0.85, $"{song.Name}: the tune fits its chords ({fits}/{strong.Count} strong notes)");
    Check(song.Lead.All(n => n.Midi is >= 62 and <= 96), $"{song.Name}: the lead stays in range ({song.Lead.Min(n => n.Midi)}-{song.Lead.Max(n => n.Midi)})");
    for (var v = 0; v < song.Versions; v++)
    {
        var timer = Stopwatch.StartNew();
        var s = song.Track(v).Samples;
        var took = timer.ElapsedMilliseconds;
        var beats = s.Length / (double)Sound.Rate * song.Bpm(v) / 60;
        var peak = s.Max(Math.Abs);
        var loud = Math.Sqrt(s.Average(x => (double)x * x));
        Check(Math.Abs(beats - song.Bars * 4) < 0.001, $"{song.Name} {v}: loops on the bar ({s.Length / (double)Sound.Rate:0.0} s, {song.Bpm(v)} bpm, rendered in {took} ms)");
        Check(peak is > 0.3f and < 1.15f && loud is > 0.06 and < 0.3, $"{song.Name} {v}: sits under the effects (peak {peak:0.00}, average {loud:0.00})");
        if (v > 0) Check(song.Bpm(v) > song.Bpm(v - 1), $"{song.Name} {v}: is faster than the one before");
        if (wavDir != null) Save(Path.Combine(wavDir, $"{song.Name.Replace(' ', '-')}-{v + 1}.wav"), s);
    }
}

// The player: rises on a bar line, calms down at the end of a phrase, and keeps its place while it isn't called.
{
    var song = TetrisMusic.Korobeiniki;
    var loop = new MusicLoop();
    const double dt = 0.04;
    for (var i = 0; i < 40; i++) loop.Play(song, 0, seconds: dt);
    var bar = Math.Ceiling(loop.Beat / 4) * 4;
    while (loop.Version == 0 && loop.Beat < 100) loop.Play(song, 2, seconds: dt);
    Check(loop.Version == 2 && loop.Beat >= bar && loop.Beat < bar + 0.2, $"it speeds up at the next bar line (beat {loop.Beat:0.00}, line {bar})");
    while (loop.Version == 2 && loop.Beat < 100) loop.Play(song, 1, seconds: dt);
    Check(loop.Version == 1 && loop.Beat >= 16 && loop.Beat < 16.2, $"and calms down at the end of the phrase (beat {loop.Beat:0.00})");
    var at = loop.Beat;
    Thread.Sleep(700);
    loop.Play(song, 1);
    var moved = (loop.Beat - at) * 60 / song.Bpm(1);
    Check(moved < 0.21, $"a 0.7 s pause moves it on by no more than one slow frame ({moved:0.00} s)");
    loop.Play(SwarmfallMusic.Boss, 9);
    Check(loop.Playing == SwarmfallMusic.Boss && loop.Version == 2 && loop.Beat == 0, "a new song starts from its top, at no more than its last version");
}

Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) FAILED.");
return failures == 0 ? 0 : 1;

static bool Fits(Chord chord, int midi) =>
    chord.Tones.Append(chord.Root + (chord.Minor ? 0 : 10)).Any(t => (t - midi) % 12 == 0);

static void Save(string path, float[] samples)
{
    using var wav = new BinaryWriter(File.Create(path));
    wav.Write("RIFF"u8); wav.Write(36 + samples.Length * 2); wav.Write("WAVEfmt "u8); wav.Write(16);
    wav.Write((short)1); wav.Write((short)1); wav.Write(Sound.Rate); wav.Write(Sound.Rate * 2); wav.Write((short)2); wav.Write((short)16);
    wav.Write("data"u8); wav.Write(samples.Length * 2);
    foreach (var s in samples) wav.Write((short)(Math.Clamp(s * 0.8f, -1, 1) * 32767));
}
