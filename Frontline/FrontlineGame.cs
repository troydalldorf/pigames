using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Effects;
using Core.Inputs;
using Core.Sounds;

namespace Frontline;

public enum FrontlineMode
{
    /// <summary>Two players, facing each other across the box.</summary>
    Versus,
    /// <summary>Player 1 against the computer, which holds the far end.</summary>
    VsComputer,
}

public enum FrontPhase { Pick, Intro, Play, Over }

/// <summary>
/// Frontline: real-time territory war for two, five minutes long.
///
/// A new map of 14 territories is drawn each game, the same for both players turned round. Each
/// starts with a capital at their own end; the rest is neutral. There are no turns: every territory
/// you hold grows a soldier a second (your capital two), and you send them off in columns that
/// march across your own land to the territory you point at. Soldiers fight one for one where
/// they arrive, and where two columns meet. Take the enemy capital to win, or hold the most land
/// when the clock runs out.
///
/// Controls: the stick hops your cursor from territory to territory. Red on your own territory
/// picks it up; Red on a target sends half its troops, Green sends all but one. Red on the picked
/// territory again, or Blue, puts it down. In 1P the picker chooses Easy, Normal or Hard first.
///
/// Runs in fixed 30-per-second steps timed by a clock, like Tic Tac Toe and Boomtown.
/// </summary>
public partial class FrontlineGame : IDuoPlayableGameElement, IOwnButtonLights, IClockTimed
{
    public const int StepsPerSecond = 30;
    private const double StepMs = 1000.0 / StepsPerSecond;

    private const int IntroSteps = 100;
    private const int OverSteps = 210;
    private const int RepeatDelay = 7;
    private const int RepeatEvery = 5;
    private const int CaptureWipeSteps = 24;

    private readonly FrontlineMode mode;
    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly int gameSteps;
    private readonly Seat[] seats = { null!, new(), new() };
    private FrontAi? ai;
    private int aiNextAt;
    private int aiFlashFrom = -1, aiFlashAt = -100;

    // Effects, in screen coordinates.
    private readonly Particles particles = new(gravity: 0f, maxParticles: 500);
    private readonly ScreenShake shake = new();
    private readonly HitStop hitStop = new();
    private readonly ScreenFlash flash = new();
    private readonly List<Ring> rings = new();
    private readonly int[] captureAt = Enumerable.Repeat(-1000, FrontMap.Count).ToArray();
    private readonly (float X, float Y)[] captureFrom = new (float, float)[FrontMap.Count];
    private readonly int[] capturedFrom = new int[FrontMap.Count];
    private readonly int[] hitAt = Enumerable.Repeat(-1000, FrontMap.Count).ToArray();

    private double lastMs = double.NaN;
    private double accumulatedMs;
    private int step;
    private int phaseAt;
    private int played;
    private int pick = 1;
    private int winner;
    private bool capitalFell;

    private sealed class Seat
    {
        public int Cursor;
        public int Source = -1;
        public int Dx, Dy, HeldSteps;
        public bool RedWas = true, GreenWas = true, BlueWas = true;
        public bool Red, Green, Blue;
        public int BumpUntil;
        public string Note = "";
        public Color NoteColor;
        public int NoteUntil;
        public (bool R, bool G, bool B)? LightShown;
        public int LightWrittenAt = int.MinValue;
    }

    /// <param name="level">Skip the picker (1P) and play at this level, for tests and tools.</param>
    /// <param name="gameSeconds">How long play lasts (tests shorten it).</param>
    public FrontlineGame(FrontlineMode mode = FrontlineMode.Versus, Func<double>? clockMs = null, Random? random = null,
        FrontLevel? level = null, int gameSeconds = 5 * 60, int? mapSeed = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        gameSteps = gameSeconds * StepsPerSecond;
        Map = FrontMap.Generate(mapSeed ?? this.random.Next());
        World = new FrontWorld(Map, new Random(this.random.Next()));
        seats[1].Cursor = Map.Capital1;
        seats[2].Cursor = Map.Capital2;
        if (mode == FrontlineMode.VsComputer && level == null) SetPhase(FrontPhase.Pick);
        else Begin(level ?? FrontLevel.Normal);
    }

    public GameOverState State { get; private set; } = GameOverState.None;

    // Read-only views, for tests and tools.
    public FrontMap Map { get; }
    public FrontWorld World { get; }
    public FrontPhase Phase { get; private set; }
    public int Steps => step;
    public int Winner => winner;
    public int PickIndex => pick;
    public int Sends { get; private set; }
    public int Captures { get; private set; }
    public int Clashes { get; private set; }
    public int Cursor(int player) => seats[player].Cursor;
    public int Source(int player) => seats[player].Source;
    public int TimeLeftSteps => Math.Max(0, gameSteps - played);
    public FrontLevel? Level => ai?.Level;
    public bool IsComputer(int player) => mode == FrontlineMode.VsComputer && player == 2;
    public bool CanPick(int player) => Phase == FrontPhase.Pick && player == 1;
    public bool CanCommand(int player) => Phase == FrontPhase.Play && !IsComputer(player);

    private void SetPhase(FrontPhase p)
    {
        Phase = p;
        phaseAt = step;
    }

    private void Begin(FrontLevel level)
    {
        if (mode == FrontlineMode.VsComputer)
        {
            ai = new FrontAi(level, new Random(random.Next()));
            World.GrowEvery = level == FrontLevel.Easy ? 36 : 30;   // Easy's land grows a little slower
        }
        SetPhase(FrontPhase.Intro);
    }

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => PlayerInput(1, console);

    // Player 2 sits at the far end, so their stick is turned round to match what they see.
    public void Handle2PInput(IPlayerConsole console)
    {
        if (!IsComputer(2)) PlayerInput(2, new PlayerConsoleInversionDecorator(console));
    }

    private void PlayerInput(int player, IPlayerConsole console)
    {
        var seat = seats[player];
        if (CanPick(player) || CanCommand(player))
        {
            var stick = console.ReadJoystick();
            var buttons = console.ReadButtons();
            seat.Dx = (stick.IsRight() ? 1 : 0) - (stick.IsLeft() ? 1 : 0);
            seat.Dy = (stick.IsDown() ? 1 : 0) - (stick.IsUp() ? 1 : 0);
            var red = buttons.IsRedPushed();
            var green = buttons.IsGreenPushed();
            var blue = buttons.IsBluePushed();
            if (red && !seat.RedWas) seat.Red = true;
            if (green && !seat.GreenWas) seat.Green = true;
            if (blue && !seat.BlueWas) seat.Blue = true;
            seat.RedWas = red;
            seat.GreenWas = green;
            seat.BlueWas = blue;
        }
        else seat.Dx = seat.Dy = 0;

        // Lights: Red and Green when a press would pick up or send; Blue while something is picked up.
        var act = CanPick(player) || CanCommand(player) && (seat.Source >= 0
            ? seat.Cursor != seat.Source && World.CanSend(seat.Source, seat.Cursor)
            : World.Owner(seat.Cursor) == player && World.Troops(seat.Cursor) >= 2);
        var lights = (R: act, G: act, B: CanCommand(player) && seat.Source >= 0);
        if (lights == seat.LightShown && step - seat.LightWrittenAt < StepsPerSecond / 2) return;
        console.LightButtons(red: lights.R, green: lights.G, blue: lights.B, yellow: false);
        seat.LightShown = lights;
        seat.LightWrittenAt = step;
    }

    // ---------- Update ----------

    public void Update()
    {
        var now = clockMs();
        if (double.IsNaN(lastMs)) lastMs = now - StepMs;
        accumulatedMs += Math.Min(200, now - lastMs);
        lastMs = now;
        var steps = (int)Math.Round(accumulatedMs / StepMs);
        accumulatedMs -= steps * StepMs;
        for (var i = 0; i < Math.Min(steps, 3); i++) Step();
    }

    private void Step()
    {
        step++;
        if (hitStop.Consume()) return;
        flash.Update();
        particles.Update();
        shake.Update();
        foreach (var r in rings) r.Update();
        rings.RemoveAll(r => !r.Active);

        switch (Phase)
        {
            case FrontPhase.Pick:
                PickStep();
                break;
            case FrontPhase.Intro:
                if (step - phaseAt >= IntroSteps)
                {
                    SetPhase(FrontPhase.Play);
                    aiNextAt = step + 20;
                    foreach (var p in new[] { 1, 2 })
                    {
                        var (x, y) = Map.Heart(World.CapitalOf(p));
                        rings.Add(new Ring(x, y, 1.3f, 20) { Color = PlayerColor(p), AltColor = Gold });
                    }
                }
                break;
            case FrontPhase.Play:
                PlayStep();
                break;
            case FrontPhase.Over:
                OverStep();
                break;
        }
        foreach (var s in seats.Skip(1)) s.Red = s.Green = s.Blue = false;
    }

    private void PickStep()
    {
        var seat = seats[1];
        if (seat.Dy != 0 && Repeat(seat))
        {
            var was = pick;
            pick = Math.Clamp(pick + seat.Dy, 0, 2);
            if (pick != was) Sfx.Play(Sfx.Tick, 0.6f);
            particles.Add(32, 24 + pick * 7, 0, 0, Color.White, 6);
        }
        if (seat.Dy == 0) seat.HeldSteps = 0;
        if (seat.Red || seat.Green)
        {
            flash.Start(2, Color.FromArgb(20, 30, 40));
            Sfx.Play(Sfx.Select);
            Begin((FrontLevel)pick);
        }
    }

    // True on the first step a direction is held, then every few steps while it stays held.
    private static bool Repeat(Seat seat)
    {
        seat.HeldSteps++;
        return seat.HeldSteps == 1 || seat.HeldSteps > RepeatDelay && (seat.HeldSteps - RepeatDelay) % RepeatEvery == 0;
    }

    private void PlayStep()
    {
        played++;

        for (var p = 1; p <= 2; p++)
        {
            if (IsComputer(p)) continue;
            var seat = seats[p];
            if (seat.Source >= 0 && World.Owner(seat.Source) != p) seat.Source = -1;
            if (seat.Dx != 0 || seat.Dy != 0)
            {
                if (Repeat(seat)) MoveCursor(seat, seat.Dx, seat.Dy);
            }
            else seat.HeldSteps = 0;
            if (seat.Blue && seat.Source >= 0)
            {
                Drop(p);
                Sfx.Play(Sfx.Back, 0.8f);
            }
            if (seat.Red || seat.Green) Press(p, seat.Green && !seat.Red);
        }

        if (ai != null && step >= aiNextAt)
        {
            aiNextAt = step + ai.ThinkSteps;
            var order = ai.Decide(World, 2, played);
            if (order != null)
            {
                aiFlashFrom = order.From;
                aiFlashAt = step;
                Dispatch(2, order.From, order.To, order.All);
            }
        }

        for (var t = 0; t < FrontMap.Count; t++) lastOwner[t] = World.Owner(t);
        var events = World.Step(step);
        foreach (var (u, what) in events.Arrivals) Arrived(u, what);
        foreach (var (x, y, a, b) in events.Clashes)
        {
            Clashes++;
            Fight(Sfx.Hit, 0.5f);
            Spark(x, y, PlayerColor(a), PlayerColor(b), 5);
        }

        if (World.CapitalFallenBy != 0)
        {
            capitalFell = true;
            End(World.CapitalFallenBy);
        }
        else if (played >= gameSteps) End(World.Leader());
    }

    private void MoveCursor(Seat seat, int dx, int dy)
    {
        var (cx, cy) = Map.Heart(seat.Cursor);
        var len = MathF.Sqrt(dx * dx + dy * dy);
        float ux = dx / len, uy = dy / len;
        var best = -1;
        var bestScore = float.MaxValue;
        for (var k = 0; k < FrontMap.Count; k++)
        {
            if (k == seat.Cursor) continue;
            var (hx, hy) = Map.Heart(k);
            float vx = hx - cx, vy = hy - cy;
            var d = MathF.Sqrt(vx * vx + vy * vy);
            if (d < 0.5f) continue;
            var cos = (vx * ux + vy * uy) / d;
            if (cos < 0.34f) continue;                 // within about 70 degrees of the push
            var score = d * (1 + 2.2f * (1 - cos));
            if (score < bestScore) { bestScore = score; best = k; }
        }
        if (best >= 0)
        {
            seat.Cursor = best;
            Sfx.Play(Sfx.Tick, 0.5f);
        }
        else seat.BumpUntil = step + 6;
    }

    private void Press(int p, bool all)
    {
        var seat = seats[p];
        var t = seat.Cursor;
        if (seat.Source < 0)
        {
            if (World.Owner(t) == p && World.Troops(t) >= 2)
            {
                seat.Source = t;
                Sfx.Play(Sfx.Click);
                var (x, y) = Map.Heart(t);
                rings.Add(new Ring(x, y, 1.0f, 7) { Color = PlayerColor(p), AltColor = Color.White });
                if (all) Note(p, "PICK THEN GO", Grey);
            }
            else
            {
                seat.BumpUntil = step + 8;
                Sfx.Play(Sfx.Error, 0.7f);
                Note(p, World.Owner(t) == p ? "TOO FEW" : "NOT YOURS", Red);
            }
            return;
        }
        if (t == seat.Source)
        {
            Drop(p);
            Sfx.Play(Sfx.Back, 0.8f);
            return;
        }
        if (!World.CanSend(seat.Source, t))
        {
            seat.BumpUntil = step + 8;
            Sfx.Play(Sfx.Error, 0.7f);
            Note(p, World.Troops(seat.Source) < 2 ? "TOO FEW" : "NO ROUTE", Red);
            return;
        }
        Dispatch(p, seat.Source, t, all);
        seat.Source = -1;
    }

    private void Drop(int p)
    {
        seats[p].Source = -1;
        Note(p, "", Grey, 0);
    }

    private void Dispatch(int p, int from, int to, bool all)
    {
        var sent = World.Send(from, to, all);
        if (sent <= 0) return;
        Sends++;
        Sfx.Play(Sfx.Whoosh, 0.5f, IsComputer(p) ? 0.85f : 1);
        var (x, y) = Map.Heart(from);
        rings.Add(new Ring(x, y, 1.4f, 9) { Color = PlayerColor(p), AltColor = Dim(PlayerColor(p), 0.4f) });
        Puff(x, y, PlayerColor(p), 6, 0.7f);
        if (!IsComputer(p))
            Note(p, World.Owner(to) == p ? $"MOVE {sent}" : $"{(all ? "ALL IN" : "ATTACK")} {sent}", PlayerColor(p));
    }

    private void Arrived(Unit u, Arrival what)
    {
        var t = u.Target;
        switch (what)
        {
            case Arrival.Reinforced:
                if (step % 3 == 0) particles.Add(u.X, u.Y, 0, -0.3f, Dim(PlayerColor(u.Owner), 0.6f), 6);
                break;
            case Arrival.Traded:
                hitAt[t] = step;
                Fight(Sfx.Hit, 0.7f);
                Spark(u.X, u.Y, PlayerColor(u.Owner), OwnerColor(World.Owner(t)), 3);
                break;
            case Arrival.Blocked:
                hitAt[t] = step;
                Fight(Sfx.Clang, 0.6f);
                Spark(u.X, u.Y, PlayerColor(u.Owner), Gold, 3);
                break;
            case Arrival.Captured:
            {
                Captures++;
                Sfx.Play(IsComputer(u.Owner) ? Sfx.PowerDown : Sfx.Score, 0.9f);
                var was = lastOwner[t];
                captureAt[t] = step;
                captureFrom[t] = (u.X, u.Y);
                capturedFrom[t] = was;
                var (x, y) = Map.Heart(t);
                rings.Add(new Ring(u.X, u.Y, 1.6f, 16) { Color = PlayerColor(u.Owner), AltColor = Color.White });
                particles.Burst(x - 3, y - 2, 7, 5, PlayerColor(u.Owner), 10);
                shake.Start(5, 1);
                if (!IsComputer(u.Owner)) Note(u.Owner, World.IsCapital(t) ? "CAPITAL!" : "TAKEN!", PlayerColor(u.Owner));
                var loser = FrontWorld.Rival(u.Owner);
                if (was == loser && !IsComputer(loser)) Note(loser, "LOST ONE", Red);
                break;
            }
        }
    }

    // Fights come thick and fast, so they share a short cooldown.
    private int lastFightSound = -100;

    private void Fight(Sound sound, float gain)
    {
        if (step - lastFightSound < 5) return;
        lastFightSound = step;
        Sfx.PlayVaried(sound, gain);
    }

    // Who held each territory at the start of the step, for the colour wipe of a capture.
    private readonly int[] lastOwner = new int[FrontMap.Count];

    private void End(int who)
    {
        winner = who;
        SetPhase(FrontPhase.Over);
        foreach (var s in seats.Skip(1)) s.Source = -1;
        if (capitalFell && who != 0)
        {
            var (x, y) = Map.Heart(World.CapitalOf(FrontWorld.Rival(who)));
            Sfx.Play(Sfx.Explosion, 0.7f);
            shake.Start(24, 2);
            hitStop.Trigger(8);
            flash.Start(4, Dim(PlayerColor(who), 0.5f));
            for (var i = 0; i < 3; i++)
                rings.Add(new Ring(x, y, 1.0f + i * 0.5f, 40) { Color = PlayerColor(who), AltColor = Gold });
            particles.Burst(x - 4, y - 3, 9, 7, Gold, 30);
        }
        else flash.Start(3, Color.FromArgb(40, 40, 50));
    }

    private void OverStep()
    {
        var t = step - phaseAt;
        if (winner != 0 && t > 40 && t % 8 == 0) Firework();
        if (t >= OverSteps && State == GameOverState.None)
            State = winner switch { 1 => GameOverState.Player1Wins, 2 => GameOverState.Player2Wins, _ => GameOverState.Draw };
    }

    private void Firework()
    {
        var c = PlayerColor(winner);
        // In the middle band, between the two verdicts.
        float x = 8 + random.Next(48), y = 26 + random.Next(12);
        for (var i = 0; i < 16; i++)
        {
            var a = i * MathF.PI * 2 / 16;
            particles.Add(x, y, MathF.Cos(a) * 0.9f, MathF.Sin(a) * 0.9f, i % 4 == 0 ? Gold : c, 20);
        }
    }

    // ---------- Effects helpers ----------

    private void Note(int p, string text, Color color, int steps = 50)
    {
        var seat = seats[p];
        seat.Note = text;
        seat.NoteColor = color;
        seat.NoteUntil = step + steps;
    }

    private void Spark(float x, float y, Color a, Color b, int count)
    {
        for (var i = 0; i < count; i++)
        {
            var ang = random.NextSingle() * MathF.PI * 2;
            var v = 0.3f + random.NextSingle() * 0.6f;
            particles.Add(x, y, MathF.Cos(ang) * v, MathF.Sin(ang) * v, i % 2 == 0 ? a : b, 6 + random.Next(6));
        }
        if (random.Next(3) == 0) particles.Add(x, y, 0, 0, Color.White, 3);
    }

    private void Puff(float x, float y, Color color, int count, float speed)
    {
        for (var i = 0; i < count; i++)
        {
            var a = random.NextSingle() * MathF.PI * 2;
            var v = speed * (0.4f + random.NextSingle() * 0.6f);
            particles.Add(x, y, MathF.Cos(a) * v, MathF.Sin(a) * v, color, 8 + random.Next(6));
        }
    }
}
