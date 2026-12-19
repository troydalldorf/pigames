using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Effects;
using Core.Scores;
using Core.Sounds;
using Skyburst.Bits;

namespace Skyburst;

public enum SkyburstMode
{
    /// <summary>One player, the whole sky, three shows back to back: Harbour, Carnival, New Year.</summary>
    Solo,
    /// <summary>Two skies side by side, one facing each seat, the same rockets in each; Carnival then New Year, most points wins.</summary>
    Duel,
}

/// <summary>
/// Skyburst: a fireworks show you fire by hand. Rockets climb from three mortars (red, green and blue)
/// and slow as they reach the top; a ring closes in on each one's burst point and its button lights at
/// the moment. Press it then and the rocket bursts into a full shell: peony, chrysanthemum, ring,
/// crossette, palm, strobe or pistil, bigger the closer you were. White rockets want a flick of the stick
/// up and go off with a bang. Rockets with a fuse hanging under them are willows: hold the button and
/// they keep pouring gold until the fuse runs out. Missed rockets fizzle and drop.
///
/// Good firing fills the crowd's cheer (the right edge); misses drain it, and an empty cheer gets the
/// show booed off. The crowd is kinder in the first show, and can't boo at all in its first eight bars. Perfect shots fill the grand meter (the left edge); when it's full, pull the stick
/// down for eight beats of grand finale: every hit throws two more shells and scores double. Combos
/// raise the multiplier to x4, and every 25 in a row puts a shape in the sky. The music is
/// written from the rockets, so each one is a note of the tune (see <see cref="SkyburstMusic"/>), and the beat is seen too: the horizon and mortars pulse on it, and each show starts with a count-in.
///
/// Runs in fixed 60-per-second ticks timed by a clock, so its timing doesn't depend on the frame rate.
/// </summary>
public partial class SkyburstGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int TicksPerSecond = 60;
    public const double TickMs = 1000.0 / TicksPerSecond;

    /// <summary>Timing windows either side of a rocket's moment.</summary>
    public const double PerfectMs = 75, GoodMs = 140, OkMs = 210;

    /// <summary>
    /// Presses reach the game a little after they happen (the controller poll, then the frame), so
    /// they're judged as if made this much earlier.
    /// </summary>
    public const double InputLagMs = 30;

    private const float StartCheer = 60;
    private const int GraceBeats = 32;
    private const int FinaleTicks = 240, ResultsTicks = 200, GrandBeats = 8, ComboShapeEvery = 25;

    private readonly SkyburstMode mode;
    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly Player[] players;
    private readonly int[] showOrder;
    private double lastMs = double.NaN, accumulatedMs;
    private int tick, showIndex, showTick, phaseTick;
    private Phase phase;
    private int chartSeed;
    private Sound? music;

    private enum Phase { Show, Finale, Results }

    public SkyburstGame(SkyburstMode mode = SkyburstMode.Solo, Func<double>? clockMs = null, Random? random = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        showOrder = Duel ? new[] { 1, 2 } : new[] { 0, 1, 2 };
        players = new Player[Duel ? 2 : 1];
        for (var i = 0; i < players.Length; i++) players[i] = new Player(i, Duel ? 32 : 64, this.random, Duel ? 0.62f : 1f);
        StartShow(0);
    }

    private bool Duel => mode == SkyburstMode.Duel;

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => "skyburst-1p";
    public string HighScoreTitle => "SKYBURST";
    /// <summary>The total over all three shows. The duel has no table: a score of 0 never qualifies.</summary>
    public int FinalScore => Duel ? 0 : players[0].Score;

    // Read-only views, for tests and tools.
    public int Ticks => tick;
    public int ShowNumber => showIndex;
    public int ShowCount => showOrder.Length;
    public ShowSpec CurrentShow => Chart.Shows[showOrder[showIndex]];
    public double ShowMs => (tick - showTick) * TickMs;
    public bool Firing => phase == Phase.Show;
    public Chart ChartOf(int player) => players[player].Chart;
    public int Score(int player) => players[player].Score;
    public float Cheer(int player) => players[player].Cheer;
    public float GrandMeter(int player) => players[player].Grand;
    public bool GrandOn(int player) => players[player].GrandUntilMs > ShowMs;
    public int Combo(int player) => players[player].Combo;
    public int BestCombo(int player) => players[player].BestCombo;
    public int Count(int player, Grade grade) => players[player].Grades[(int)grade];
    public int Booed(int player) => players[player].TimesBooed;
    public int Sparks(int player) => players[player].Pyro.SparkCount;
    public Fireworks PyroOf(int player) => players[player].Pyro;

    private void StartShow(int index)
    {
        showIndex = index;
        showTick = tick;
        phase = Phase.Show;
        phaseTick = tick;
        chartSeed = random.Next();
        foreach (var p in players)
        {
            p.Chart = new Chart(Chart.Shows[showOrder[index]], chartSeed);
            p.Cheer = Math.Max(p.Cheer, StartCheer);
            p.Out = false;
            p.GrandUntilMs = -1;
            p.ShowScore = 0;
            p.ShowStartGrades = (int[])p.Grades.Clone();
        }
        // Both duel skies have the same rockets, so one track serves them; player 2's rockets get their notes too.
        foreach (var p in players.Reverse()) music = SkyburstMusic.For(p.Chart);
    }

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => ReadPlayer(players[0], console);

    // Each sky faces its own seat, so player 2's stick needs no turning round.
    public void Handle2PInput(IPlayerConsole console)
    {
        if (Duel) ReadPlayer(players[1], console);
    }

    private void ReadPlayer(Player p, IPlayerConsole console)
    {
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        var now = new[] { buttons.IsRedPushed(), buttons.IsGreenPushed(), buttons.IsBluePushed(), stick.IsUp() };
        for (var lane = 0; lane < 4; lane++)
        {
            if (now[lane] && !p.Held[lane]) p.Pending[lane] = true;
            p.Held[lane] = now[lane];
        }
        var down = stick.IsDown();
        if (down && !p.DownWas) p.PendingGrand = true;
        p.DownWas = down;

        // Each button lights at its rocket's moment and stays lit while a willow is held,
        // in time with the music. Written only when they change, or every half second.
        var ms = ShowMs;
        var lights = new bool[3];
        if (phase == Phase.Show && !p.Out)
            foreach (var n in p.Chart.Notes)
            {
                if (n.TimeMs - ms > 200) break;
                if (n.Lane == Lane.Up) continue;
                if ((!n.Judged && Math.Abs(n.TimeMs - ms) <= PerfectMs + 25) || n.Holding) lights[(int)n.Lane] = true;
            }
        var shown = (lights[0], lights[1], lights[2]);
        if (shown == p.LightsShown && tick - p.LightsWrittenAt < TicksPerSecond / 2) return;
        console.LightButtons(red: lights[0], green: lights[1], blue: lights[2], yellow: false);
        p.LightsShown = shown;
        p.LightsWrittenAt = tick;
    }

    // ---------- Ticks ----------

    public void Update()
    {
        var now = clockMs();
        if (double.IsNaN(lastMs)) lastMs = now - TickMs;
        accumulatedMs += Math.Min(200, now - lastMs);
        lastMs = now;
        var ticks = (int)(accumulatedMs / TickMs);
        accumulatedMs -= ticks * TickMs;
        for (var i = 0; i < Math.Min(ticks, 8); i++) Tick();
        // The music follows the show's clock, through the closing barrage and the results; a boo cuts it off.
        if (music != null && State == GameOverState.None && !players.All(p => p.Out))
            Audio.Music(music, (ShowMs + accumulatedMs) / 1000, 0.85f);
    }

    private void Tick()
    {
        tick++;
        var ms = ShowMs;
        foreach (var p in players)
        {
            p.Pyro.Update();
            p.StepEffects();
            if (phase == Phase.Show && !p.Out) TickPlaying(p, ms);
            else p.ClearPending();
        }

        switch (phase)
        {
            case Phase.Show:
                var soloBooed = !Duel && players[0].Out;
                var allOut = players.All(p => p.Out);
                var done = ms >= players[0].Chart.EndMs && players.All(p => p.Out || p.Chart.Notes.All(n => n.Judged && !n.Holding));
                if (soloBooed || allOut) EnterResults();
                else if (done)
                {
                    phase = Phase.Finale;
                    phaseTick = tick;
                    foreach (var p in players)
                        if (!p.Out && CurrentShow.Name == "NEW YEAR") WriteYear(p);
                }
                break;
            case Phase.Finale:
                foreach (var p in players) TickFinale(p, tick - phaseTick);
                if (tick - phaseTick >= FinaleTicks) EnterResults();
                break;
            case Phase.Results:
                if (tick - phaseTick < ResultsTicks) break;
                var over = (!Duel && players[0].Out) || showIndex + 1 >= showOrder.Length;
                if (!over) StartShow(showIndex + 1);
                else if (State == GameOverState.None)
                    State = !Duel ? GameOverState.EndOfGame
                        : players[0].Score > players[1].Score ? GameOverState.Player1Wins
                        : players[1].Score > players[0].Score ? GameOverState.Player2Wins : GameOverState.Draw;
                break;
        }
    }

    private void EnterResults()
    {
        phase = Phase.Results;
        phaseTick = tick;
        foreach (var p in players)
        {
            // A show that's seen out earns ten points per percent of cheer.
            p.Bonus = p.Out ? 0 : (int)MathF.Round(p.Cheer) * 10;
            p.Score += p.Bonus;
            p.ShowScore += p.Bonus;
        }
    }

    private void TickPlaying(Player p, double ms)
    {
        var chart = p.Chart;
        var judgeMs = ms - InputLagMs;

        // Presses.
        for (var lane = 0; lane < 4; lane++)
        {
            if (!p.Pending[lane]) continue;
            p.Pending[lane] = false;
            Note? best = null;
            foreach (var n in chart.Notes)
            {
                if (n.TimeMs - judgeMs > OkMs) break;
                if (n.Judged || (int)n.Lane != lane || Math.Abs(n.TimeMs - judgeMs) > OkMs) continue;
                best = n;
                break;
            }
            if (best == null) Stray(p, (Lane)lane);
            else Fire(p, best, judgeMs - best.TimeMs, ms);
            if (p.Out) return;
        }
        if (p.PendingGrand)
        {
            p.PendingGrand = false;
            if (p.Grand >= 1 && p.GrandUntilMs < ms)
            {
                p.Grand = 0;
                p.GrandUntilMs = ms + GrandBeats * chart.BeatMs;
                p.Pyro.Flash(Fireworks.Gold, 0.35f);
                Sfx.Play(Sfx.PowerUp);
                p.Shake = 10;
                p.Say("GRAND!", p.W / 2f, 22, Fireworks.Gold, 70);
                p.CrowdJump = 1;
            }
        }

        foreach (var n in chart.Notes)
        {
            if (n.TimeMs - ms > chart.FlightMs + 50) break;
            // Rockets in the air leave sparks; willows have a thicker tail.
            if (!n.Judged && ms >= n.TimeMs - chart.FlightMs)
            {
                var (x, y) = RocketAt(p, n, ms);
                p.Pyro.Trail(x, y, LaneColor(n.Lane), n.Hold);
                if (ms > n.TimeMs && tick % 2 == 0) p.Pyro.Trail(x, y - 1, Color.White, false);
            }
            if (!n.Judged && ms - InputLagMs > n.TimeMs + OkMs) Miss(p, n);
            if (n.Holding) TickHold(p, n, ms);
        }
    }

    private void TickHold(Player p, Note n, double ms)
    {
        var x = n.X * p.W;
        if (!p.Held[(int)n.Lane] && ms < n.EndMs - GoodMs)
        {
            // Let go early: the willow stops pouring.
            n.Holding = false;
            p.Say("DROP", x, n.Y - 4, Dim(Fireworks.Gold, 0.6f), 30);
            return;
        }
        p.Pyro.Cascade(x, n.Y + 4, 12);
        if (tick % 9 == 0) Sfx.PlayVaried(SkyburstSounds.Crackle, 0.7f, 0.2f);
        var beat = p.Chart.BeatMs;
        while (n.LastHoldTickMs + beat / 2 <= Math.Min(ms, n.EndMs))
        {
            n.LastHoldTickMs += beat / 2;
            Award(p, 10, ms);
        }
        if (ms < n.EndMs) return;
        n.Holding = false;
        n.HoldDone = true;
        Award(p, 50, ms);
        p.Pyro.Burst(FireworkShell.Strobe, x, n.Y + 2, LaneColor(n.Lane), Color.White, 0.55f);
        Sfx.Play(SkyburstSounds.Burst, 0.8f);
        p.CrowdJump = 1;
    }

    private void Fire(Player p, Note n, double early, double ms)
    {
        var off = Math.Abs(early);
        var grade = off <= PerfectMs ? Grade.Perfect : off <= GoodMs ? Grade.Good : Grade.Ok;
        n.Grade = grade;
        p.Grades[(int)grade]++;
        p.Combo++;
        p.BestCombo = Math.Max(p.BestCombo, p.Combo);
        p.Cheer = Math.Min(100, p.Cheer + grade switch { Grade.Perfect => 3, _ => 2 });
        if (p.GrandUntilMs < ms) p.Grand = Math.Min(1, p.Grand + grade switch { Grade.Perfect => 0.06f, Grade.Good => 0.03f, _ => 0 });
        Award(p, grade switch { Grade.Perfect => 100, Grade.Good => 60, _ => 30 }, ms);

        var x = n.X * p.W;
        var y = n.Y;
        var (main, second) = ShellColors(n.Lane);
        var size = grade switch { Grade.Perfect => 1 + Math.Min(p.Combo, 30) * 0.006f, Grade.Good => 0.74f, _ => 0.5f };
        var kind = grade == Grade.Ok && n.Shell != FireworkShell.Willow && n.Shell != FireworkShell.Salute ? FireworkShell.Peony : n.Shell;
        p.Pyro.Burst(kind, x, y, main, second, size);
        if (n.Lane == Lane.Up) Sfx.Play(SkyburstSounds.Salute);
        else if (grade == Grade.Ok) Sfx.PlayVaried(SkyburstSounds.Pop);
        else Sfx.Play(SkyburstSounds.Burst, grade == Grade.Perfect ? 1 : 0.8f, grade == Grade.Perfect ? 1 + Math.Min(p.Combo, 30) * 0.01f : 0.95f);
        if (grade == Grade.Perfect && p.Combo > 1) Sfx.Play(SkyburstSounds.Chime, 1, (float)(n.Pitch * 2 / 880));
        if (n.Lane == Lane.Up) p.Shake = 8;
        if (grade != Grade.Perfect) p.Say(early < 0 ? "EARLY" : "LATE", x, y + 8, Dim(LaneColor(n.Lane), 0.55f), 26);
        if (grade == Grade.Perfect) p.CrowdJump = Math.Max(p.CrowdJump, 0.6f);

        if (p.GrandUntilMs > ms)
        {
            // Grand finale: two more shells either side, a little lower.
            foreach (var side in new[] { -1, 1 })
            {
                var sx = Math.Clamp(x + side * p.W * 0.28f, 4, p.W - 4);
                var (m2, s2) = ShellColors((Lane)random.Next(3));
                p.Pyro.Burst(random.Next(2) == 0 ? FireworkShell.Peony : FireworkShell.Chrysanthemum, sx, y + 6 + random.Next(6), m2, s2, 0.6f);
            }
        }

        if (n.Hold)
        {
            n.Holding = p.Held[(int)n.Lane];
            n.LastHoldTickMs = n.TimeMs;
        }

        if (p.Combo % ComboShapeEvery == 0)
        {
            var heart = p.Combo / ComboShapeEvery % 2 == 1;
            p.Pyro.Shape(heart ? Fireworks.HeartOutline : Fireworks.StarOutline, p.W / 2f, 18, heart ? Color.FromArgb(255, 70, 140) : Fireworks.Gold, 1);
            Sfx.Play(Sfx.Bonus);
            p.Say($"{p.Combo} COMBO", p.W / 2f, 32, Color.White, 60);
            p.CrowdJump = 1;
        }
    }

    private void Miss(Player p, Note n)
    {
        n.Grade = Grade.Miss;
        p.Grades[(int)Grade.Miss]++;
        p.Combo = 0;
        p.Cheer = Math.Max(GraceFloor(p), p.Cheer - MissCost);
        var (x, y) = RocketAt(p, n, n.TimeMs);
        p.Pyro.Dud(x, y);
        Sfx.Play(SkyburstSounds.Fizzle);
        p.Say("MISS", x, y + 6, Color.FromArgb(150, 60, 60), 30);
        if (p.Cheer <= 0) BooOff(p);
    }

    /// <summary>A press with nothing to fire: the crowd notices. Mashing every button empties the cheer fast.</summary>
    private void Stray(Player p, Lane lane)
    {
        p.Cheer = Math.Max(GraceFloor(p), p.Cheer - (CurrentShow.Level == 0 ? 1.5f : 2));
        p.Pyro.Fizzle(MortarX(p, lane), Horizon - 1, LaneColor(lane));
        Sfx.Play(Sfx.Error, 0.6f);
        if (p.Cheer <= 0) BooOff(p);
    }

    /// <summary>
    /// How much a miss costs the cheer. The crowd forgives more in the first show, where people are
    /// still finding the beat: a newcomer hitting two rockets in three gets through.
    /// </summary>
    private float MissCost => CurrentShow.Level switch { 0 => 3, 1 => 5, _ => 6 };

    /// <summary>The first eight bars of the first show can't boo anyone off: the cheer bottoms out at 5.</summary>
    private float GraceFloor(Player p) => CurrentShow.Level == 0 && p.Chart.BeatAt(ShowMs) < GraceBeats ? 5 : 0;

    private void BooOff(Player p)
    {
        if (p.Out) return;
        p.Out = true;
        p.TimesBooed++;
        Sfx.Play(Sfx.PowerDown);
        foreach (var other in p.Chart.Notes) other.Holding = false;
        p.Say("BOOED", p.W / 2f, 30, Color.FromArgb(255, 80, 60), 200);
    }

    private void Award(Player p, int points, double ms)
    {
        var multiplier = 1 + Math.Min(p.Combo, 30) / 10;
        if (p.GrandUntilMs > ms) multiplier *= 2;
        p.Score += points * multiplier;
        p.ShowScore += points * multiplier;
    }

    private void TickFinale(Player p, int t)
    {
        if (p.Out) return;
        // The show's own finale: a barrage, thicker the louder the crowd. On New Year the year hangs
        // in the sky first, and the shells keep below it.
        var newYear = CurrentShow.Name == "NEW YEAR";
        if (newYear && t < 50) return;
        if (t < FinaleTicks - 70 && random.NextDouble() < 0.05 + p.Cheer / 100 * 0.18)
        {
            var lane = (Lane)random.Next(3);
            var (main, second) = ShellColors(lane);
            var kinds = new[] { FireworkShell.Peony, FireworkShell.Chrysanthemum, FireworkShell.Ring, FireworkShell.Crossette, FireworkShell.Palm, FireworkShell.Pistil, FireworkShell.Willow };
            p.Pyro.Burst(kinds[random.Next(kinds.Length)], p.W * (0.15f + (float)random.NextDouble() * 0.7f), (newYear ? 24 : 10) + random.Next(newYear ? 12 : 20), main, second, 0.6f + (float)random.NextDouble() * 0.5f);
            p.CrowdJump = 1;
        }
        if (t == FinaleTicks - 70 && p.Cheer >= 50)
        {
            p.Pyro.Burst(FireworkShell.Salute, p.W / 2f, newYear ? 30 : 14, Color.White, Color.White, 1.2f);
            p.Shake = 12;
        }
    }

    private static void WriteYear(Player p)
    {
        var now = DateTime.Now;
        var year = (now.Month == 12 ? now.Year + 1 : now.Year).ToString();
        p.Pyro.Write(year, p.W / 2f, 8, Fireworks.Gold, scale: 2, life: FinaleTicks);
        p.Pyro.Flash(Fireworks.Gold, 0.3f);
    }

    // ---------- Geometry ----------

    /// <summary>The y of the horizon, where the mortars sit.</summary>
    private int Horizon => showOrder[showIndex] == 1 ? 53 : 50;

    private float MortarX(Player p, Lane lane) => p.W * lane switch { Lane.Red => 0.2f, Lane.Green => 0.5f, Lane.Blue => 0.8f, _ => 0.5f };

    /// <summary>Where a rocket's head is: it climbs from its mortar and slows to a stop at its burst point.</summary>
    private (float X, float Y) RocketAt(Player p, Note n, double ms)
    {
        var flight = p.Chart.FlightMs;
        var t = (float)Math.Clamp((ms - (n.TimeMs - flight)) / flight, 0, 1);
        var x0 = MortarX(p, n.Lane);
        var y0 = Horizon - 1;
        var ease = 1 - (1 - t) * (1 - t);
        return (x0 + (n.X * p.W - x0) * t, y0 + (n.Y - y0) * ease);
    }



    private (Color Main, Color Second) ShellColors(Lane lane)
    {
        var set = lane switch
        {
            Lane.Red => RedShells,
            Lane.Green => GreenShells,
            Lane.Blue => BlueShells,
            _ => new[] { Color.White },
        };
        var main = set[random.Next(set.Length)];
        var second = random.Next(3) switch { 0 => Color.White, 1 => Fireworks.Gold, _ => set[random.Next(set.Length)] };
        return (main, second);
    }

    private static readonly Color[] RedShells = { Color.FromArgb(255, 40, 56), Color.FromArgb(255, 50, 160), Color.FromArgb(255, 112, 24) };
    private static readonly Color[] GreenShells = { Color.FromArgb(50, 255, 80), Color.FromArgb(170, 255, 30), Color.FromArgb(30, 240, 180) };
    private static readonly Color[] BlueShells = { Color.FromArgb(50, 100, 255), Color.FromArgb(40, 210, 255), Color.FromArgb(150, 70, 255) };

    private static Color LaneColor(Lane lane) => lane switch
    {
        Lane.Red => Color.FromArgb(255, 50, 50),
        Lane.Green => Color.FromArgb(50, 240, 80),
        Lane.Blue => Color.FromArgb(70, 120, 255),
        _ => Color.White,
    };

    private static Color Dim(Color c, float f) => Color.FromArgb((int)(c.R * f), (int)(c.G * f), (int)(c.B * f));

    /// <summary>One seat: their sky, their copy of the show's rockets, their buttons and their score.</summary>
    private class Player
    {
        public Player(int id, int width, Random random, float scale)
        {
            Id = id;
            W = width;
            Pyro = new Fireworks(width, 64, random, scale);
            Chart = new Chart(Chart.Shows[0], 0);
        }

        public int Id { get; }
        public int W { get; }
        public Fireworks Pyro { get; }
        public Chart Chart;

        public int Score, ShowScore, Bonus, Combo, BestCombo, TimesBooed;
        public readonly int[] Grades = new int[5];
        public int[] ShowStartGrades = new int[5];
        public float Cheer = StartCheer, Grand;
        public double GrandUntilMs = -1;
        public bool Out;

        // Input, latched between frames and used on the next tick. Lanes: red, green, blue, stick up.
        public readonly bool[] Held = new bool[4], Pending = new bool[4];
        public bool PendingGrand, DownWas;
        public (bool, bool, bool) LightsShown;
        public int LightsWrittenAt = -100;

        // Effects.
        public int Shake;
        public float CrowdJump;
        public readonly List<(string Text, float X, float Y, Color Color, int Life)> Words = new();

        public void Say(string text, float x, float y, Color color, int life) => Words.Add((text, x, y, color, life));

        public void ClearPending()
        {
            Array.Clear(Pending);
            PendingGrand = false;
        }

        public void StepEffects()
        {
            if (Shake > 0) Shake--;
            CrowdJump = Math.Max(0, CrowdJump - 0.012f);
            for (var i = Words.Count - 1; i >= 0; i--)
            {
                var w = Words[i];
                if (w.Life <= 1) Words.RemoveAt(i);
                else Words[i] = (w.Text, w.X, w.Y - 0.08f, w.Color, w.Life - 1);
            }
        }
    }
}
