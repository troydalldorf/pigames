using System.Diagnostics;
using Brinkrun.Bits;
using Core;
using Core.Display;
using Core.Scores;
using Core.Sounds;

namespace Brinkrun;

public enum BrinkrunMode
{
    /// <summary>Three lamps, the whole screen, as far as you can go.</summary>
    Solo,
    /// <summary>Two 32-wide halves on the same course; a fall only costs time; first through the third gate wins.</summary>
    Race,
}

/// <summary>
/// Brinkrun: a corner-turning runner. You carry a lamp across a blacked-out city's rooftop
/// catwalks. The stick changes lane, and near a corner it turns (an early press waits for the
/// corner). Up or Green jumps, Down or Blue slides, and Red (lit when the meter is full) burns a
/// flare: speed, smashing, auto-turns and a spark magnet. Turning in the glowing last metres
/// before a corner is PERFECT and raises the multiplier to x5. A gate every 650 m tallies the
/// district and lights more of the skyline. Yellow pauses, as everywhere.
///
/// Runs in fixed 60-per-second ticks timed by a clock, so its speed doesn't depend on the frame rate.
/// </summary>
public sealed class BrinkrunGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int TicksPerSecond = 60, RaceGates = 3;
    private const double TickMs = 1000.0 / TicksPerSecond;
    private const int IntroTicks = 120, TallyTicks = 230, CardTicks = 140, SoloEndTicks = 300, RaceEndTicks = 240, BrownoutTicks = 90;

    private readonly BrinkrunMode mode;
    private readonly Func<double> clockMs;
    private readonly Player[] players;
    private readonly int best;
    private double lastMs = double.NaN, accumulatedMs;
    private int tick, introLeft = IntroTicks, overAt = -1, winner = -1;

    private sealed class Player
    {
        public Run Run = null!;
        public Scene Scene = null!;
        public RunInput Pending;
        public bool WasLeft, WasRight, WasUp, WasDown, WasGreen, WasBlue, WasRed, GreenTap;
        public int Card = CardTicks, Tally;
        public (bool Red, bool Green) LightsShown = (true, true);
        public int LightsAt = -100, SparkAt = -100;
        /// <summary>Plays for this seat when nobody is there (the sim, or a demo).</summary>
        public bool Auto;
    }

    public BrinkrunGame(BrinkrunMode mode = BrinkrunMode.Solo, Func<double>? clockMs = null, uint? seed = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        var s = seed ?? (uint)Random.Shared.Next();
        players = new Player[Race ? 2 : 1];
        for (var i = 0; i < players.Length; i++)
            players[i] = new Player { Run = new Run(s, endless: Race), Scene = new Scene(Race ? 32 : 64) };
        if (!Race) best = HighScoreTable.Load(HighScoreKey).Entries.FirstOrDefault()?.Score ?? 0;
    }

    private bool Race => mode == BrinkrunMode.Race;

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => "brinkrun-1p";
    public string HighScoreTitle => "BRINKRUN";
    /// <summary>The race has no table: a score of 0 never qualifies.</summary>
    public int FinalScore => Race ? 0 : players[0].Run.FinalScore;

    // Read-only views, for tests and tools.
    public int Ticks => tick;
    public Run RunOf(int player) => players[player].Run;
    public Scene SceneOf(int player) => players[player].Scene;
    public int Winner => winner;
    public bool Playing => introLeft == 0 && overAt < 0;
    /// <summary>Lets the autopilot play a seat (the sim uses it; so could an attract mode).</summary>
    public void SetAutopilot(int player, bool on) => players[player].Auto = on;

    // ---------- input ----------

    public void HandleInput(IPlayerConsole console) => Read(players[0], console);

    // Player 2's half faces their seat, so their stick needs no turning round.
    public void Handle2PInput(IPlayerConsole console)
    {
        if (Race) Read(players[1], console);
    }

    private void Read(Player p, IPlayerConsole console)
    {
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        bool left = stick.IsLeft(), right = stick.IsRight(), up = stick.IsUp(), down = stick.IsDown();
        bool green = buttons.IsGreenPushed(), blue = buttons.IsBluePushed(), red = buttons.IsRedPushed();
        if (left && !p.WasLeft) p.Pending.Left = true;
        if (right && !p.WasRight) p.Pending.Right = true;
        if ((up && !p.WasUp) || (green && !p.WasGreen)) p.Pending.Jump = true;
        if ((down && !p.WasDown) || (blue && !p.WasBlue)) p.Pending.Slide = true;
        if (red && !p.WasRed) p.Pending.Flare = true;
        if (green && !p.WasGreen) p.GreenTap = true;
        (p.WasLeft, p.WasRight, p.WasUp, p.WasDown, p.WasGreen, p.WasBlue, p.WasRed) = (left, right, up, down, green, blue, red);

        // Red lights when the flare is ready; Green while a prompt waits for it. Written only when
        // they change (each write is a slow I2C transfer), or every half second.
        var lights = (Red: Playing && p.Run.FlareReady, Green: introLeft > 0 || overAt >= 0 && !Race);
        if (lights == p.LightsShown && tick - p.LightsAt < TicksPerSecond / 2) return;
        console.LightButtons(red: lights.Red, green: lights.Green, blue: false, yellow: false);
        p.LightsShown = lights;
        p.LightsAt = tick;
    }

    // ---------- ticks ----------

    public void Update()
    {
        var now = clockMs();
        if (double.IsNaN(lastMs)) lastMs = now - TickMs;
        accumulatedMs += Math.Min(200, now - lastMs);
        lastMs = now;
        var ticks = (int)(accumulatedMs / TickMs);
        accumulatedMs -= ticks * TickMs;
        for (var i = 0; i < Math.Min(ticks, 8); i++) Tick();
    }

    private void Tick()
    {
        tick++;
        foreach (var p in players) p.Scene.Step(p.Run);
        if (introLeft > 0)
        {
            introLeft--;
            // Green skips the title in 1P. A race always counts down, so both seats start together.
            if (!Race && players[0].GreenTap && introLeft < IntroTicks - 20) introLeft = 0;
            foreach (var p in players) p.Pending = default;
            ClearTaps();
            return;
        }
        if (overAt >= 0)
        {
            var waited = tick - overAt;
            if (!Race && players[0].GreenTap && waited > 60 || waited >= (Race ? RaceEndTicks : SoloEndTicks))
                State = Race ? (winner == 0 ? GameOverState.Player1Wins : GameOverState.Player2Wins) : GameOverState.EndOfGame;
            ClearTaps();
            return;
        }
        for (var i = 0; i < players.Length; i++)
        {
            var p = players[i];
            var input = p.Auto ? Autopilot.Decide(p.Run, tick) : p.Pending;
            p.Pending = default;
            p.Run.Tick(tick, input);
            p.Scene.React(p.Run);
            if (p.Card > 0) p.Card--;
            if (p.Tally > 0 && --p.Tally == 0) p.Card = CardTicks;
            foreach (var e in p.Run.Events)
            {
                PlayEvent(p, e);
                if (e == RunEvent.Gate) p.Tally = Race ? 0 : TallyTicks;
                if (e == RunEvent.Gate && Race) p.Card = CardTicks;
                if (e == RunEvent.Flare && Race) players[1 - i].Scene.Brownout = BrownoutTicks;
            }
        }
        ClearTaps();
        if (Race)
        {
            for (var i = 0; i < 2 && winner < 0; i++)
                if (players[i].Run.District >= RaceGates) winner = i;
            if (winner >= 0) overAt = tick;
        }
        else if (players[0].Run.Out) overAt = tick;
    }

    private void PlayEvent(Player p, RunEvent e)
    {
        switch (e)
        {
            case RunEvent.Lane: Sfx.PlayVaried(Sfx.Step, 0.7f); break;
            case RunEvent.Jump: Sfx.Play(Sfx.Jump, 0.8f); break;
            case RunEvent.Slide: Sfx.Play(Sfx.Skid, 0.6f, 1.2f); break;
            case RunEvent.Spark:
                if (tick - p.SparkAt < 6) break;
                p.SparkAt = tick;
                Sfx.Play(Sfx.Pickup, 0.6f, 1 + 0.05f * Math.Min(p.Run.Combo, 8));
                break;
            case RunEvent.Gem: Sfx.Play(Sfx.Coin, 0.8f); break;
            case RunEvent.Perfect: Sfx.Play(Sfx.Combo, 1, 1 + 0.08f * Math.Min(p.Run.Combo, 5)); break;
            case RunEvent.Turn: Sfx.Play(Sfx.Whoosh, 0.7f); break;
            case RunEvent.Stumble: Sfx.Play(Sfx.Hit); break;
            case RunEvent.Crash: Sfx.Play(Sfx.Crash, 0.8f); break;
            case RunEvent.Smash: Sfx.Play(Sfx.Break); break;
            case RunEvent.Gate: Sfx.Play(Sfx.LevelUp); break;
            case RunEvent.OneUp: Sfx.Play(Sfx.ExtraLife); break;
            case RunEvent.Flare: Sfx.Play(Sfx.PowerUp); break;
            case RunEvent.Bolt: Sfx.Play(Sfx.Zap, 0.8f); break;
            case RunEvent.Respawn: Sfx.Play(Sfx.Spawn, 0.7f); break;
            case RunEvent.Out: Sfx.Play(Sfx.Die); break;
        }
    }

    private void ClearTaps()
    {
        foreach (var p in players) p.GreenTap = false;
    }

    // ---------- drawing ----------

    public void Draw(IDisplay display)
    {
        for (var i = 0; i < players.Length; i++)
        {
            var p = players[i];
            p.Scene.Draw(p.Run, tick);
            if (Race) DrawRaceHud(p, i);
            else DrawSoloHud(p);
            p.Scene.Blit(display, 0, rotated: i == 1);
        }
    }

    private void DrawSoloHud(Player p)
    {
        var r = p.Run;
        var sc = p.Scene;
        var dc = Scene.DistrictColor(r.District);
        if (introLeft > 0)
        {
            sc.Dim(0.5f);
            sc.TextCentered(9, "BRINK", dc, 2);
            sc.TextCentered(21, "RUN", Scene.Lamp, 2);
            sc.TextCentered(36, "TURN AT CORNERS", Scene.White);
            sc.TextCentered(43, "OUTRUN THE DARK", Scene.White);
            sc.TextCentered(52, "BEST " + best, Scene.Spark);
            return;
        }
        for (var i = 0; i < Math.Max(0, r.Lives); i++)
        {
            sc.Rect(1 + i * 4, 1, 3, 3, new Rgb(140, 80, 20));
            sc.Set(2 + i * 4, 2, new Rgb(255, 210, 120));
        }
        sc.TextRight(1, r.FinalScore.ToString(), Scene.White);
        if (r.Combo > 1) sc.TextCentered(1, "X" + r.Combo, dc);
        DrawMeter(p);
        if (r.FlareReady && ((tick >> 4) & 1) != 0 && Playing) sc.TextCentered(57, "RED FLARE", new Rgb(255, 90, 60));
        sc.DrawPops();

        if (p.Tally > 0)
        {
            var t = TallyTicks - p.Tally;
            var g = r.LastGate;
            sc.Panel(12, 52);
            sc.TextCentered(15, Scene.Districts[g.District % 4].Name, Scene.DistrictColor(g.District));
            sc.TextCentered(22, "CLEAR", Scene.White);
            if (t > 30)
            {
                sc.Text(5, 31, "SPARKS", Scene.Spark);
                var v = g.Sparks + " X5";
                sc.Text(59 - Core.Fonts.TinyFont.Width(v), 31, v, Scene.Spark);
            }
            if (t > 60)
            {
                var green = new Rgb(120, 255, 140);
                sc.Text(5, 38, "NO HIT", green);
                var v = g.Clean > 0 ? "1000" : "0";
                sc.Text(59 - Core.Fonts.TinyFont.Width(v), 38, v, green);
            }
            if (t > 90 && ((tick >> 3) & 1) != 0) sc.TextCentered(45, "LIGHTS ON", Scene.Lamp);
        }
        else if (p.Card > 0 && overAt < 0)
        {
            sc.Panel(22, 41);
            sc.TextCentered(25, "DISTRICT " + (r.District + 1), Scene.White);
            sc.TextCentered(33, Scene.Districts[r.District % 4].Name, dc);
        }
        if (overAt >= 0)
        {
            sc.Panel(14, 52);
            sc.TextCentered(17, "GAME OVER", Scene.Red);
            var score = r.FinalScore.ToString();
            sc.TextCentered(26, score, Scene.White, score.Length <= 7 ? 2 : 1);
            sc.TextCentered(39, "BEST " + Math.Max(best, r.FinalScore), Scene.Spark);
            sc.TextCentered(46, r.Dist.ToString("0") + " M", new Rgb(150, 150, 180));
        }
    }

    private void DrawRaceHud(Player p, int i)
    {
        var r = p.Run;
        var sc = p.Scene;
        var rival = players[1 - i].Run;
        var dc = Scene.DistrictColor(r.District);
        if (introLeft > 0)
        {
            sc.Dim(0.55f);
            sc.TextCentered(8, "RACE", dc);
            sc.TextCentered(15, "TO GATE", Scene.White);
            sc.TextCentered(22, RaceGates.ToString(), Scene.White);
            var count = 1 + introLeft / 40;
            sc.TextCentered(36, count.ToString(), Scene.Lamp, 2);
            return;
        }
        var ahead = r.Dist >= rival.Dist;
        sc.Text(1, 1, ahead ? "1ST" : "2ND", ahead ? new Rgb(120, 255, 140) : new Rgb(255, 110, 90));
        sc.TextRight(1, Math.Min(r.District, RaceGates) + "/" + RaceGates, dc);
        DrawMeter(p);
        sc.DrawPops();
        if (p.Card > 0 && overAt < 0 && r.District < RaceGates)
        {
            sc.Panel(24, 39);
            sc.TextCentered(27, "GATE " + r.District, Scene.White);
            sc.TextCentered(33, "D" + (r.District + 1), dc);
        }
        if (overAt >= 0)
        {
            sc.Panel(20, 44);
            var won = winner == i;
            sc.TextCentered(24, won ? "WIN" : "LOSE", won ? new Rgb(120, 255, 140) : Scene.Red, 2);
            sc.TextCentered(37, r.Dist.ToString("0") + "M", Scene.White);
        }
    }

    private void DrawMeter(Player p)
    {
        var r = p.Run;
        var sc = p.Scene;
        var w = r.Meter * sc.Width / Run.MeterFull;
        var full = r.Meter >= Run.MeterFull;
        for (var x = 0; x < w; x++)
            sc.Set(x, 63, full ? ((tick >> 3) & 1) != 0 ? Scene.White : Scene.Lamp : Scene.Lamp * 0.7f);
    }
}
