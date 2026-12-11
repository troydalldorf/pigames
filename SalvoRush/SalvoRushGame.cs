using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Effects;
using Core.Inputs;
using Core.Sounds;

namespace SalvoRush;

public enum SalvoMode
{
    /// <summary>Two players, one at each end of the box.</summary>
    Versus,
    /// <summary>Player 1 against the computer, which fires from the far end.</summary>
    VsComputer,
}

public enum SalvoPhase
{
    Pick,
    Intro,
    Play,
    RoundOver,
    MatchOver,
}

/// <summary>
/// Salvo Rush: a sea battle with no turns. Each player has a hidden fleet (4, 3, 3, 2, 2) in a
/// 10x10 sea. Nobody sees any fleet, their own included, so the shared screen gives nothing away.
///
/// The screen splits across the middle. The half nearest you is the enemy's sea; player 2's half
/// is turned round so it reads the right way up from the far end. Both players fire at once:
///   Stick: move your crosshair (hold to repeat).
///   Red: fire. A shell flies in from your edge; 0.8 s to reload (the red bar, and the Red button lights when ready).
///   Blue: sonar. Counts the ship cells in the 3x3 round the crosshair; 8 s to recharge (the cyan bar).
///         An empty sweep clears the water it covered.
/// Ships never touch, so sinking one clears the water round it. First to sink the whole enemy fleet
/// wins the round; first to two rounds wins the match. Against the computer, player 1 picks Easy,
/// Normal or Hard first.
///
/// The line across the middle fills with each player's colour as they land hits: a tug of war.
///
/// Runs in fixed 30-per-second steps timed by a clock, like Tic Tac Toe and Othello.
/// </summary>
public partial class SalvoRushGame : IDuoPlayableGameElement, IOwnButtonLights, IClockTimed
{
    public const int StepsPerSecond = 30;
    private const double StepMs = 1000.0 / StepsPerSecond;

    public const int ReloadSteps = 24;        // 0.8 s.
    public const int SonarSteps = 240;        // 8 s.
    public const int RoundsToWin = 2;
    private const int FlightSteps = 9;
    private const int RepeatDelay = 7;
    private const int RepeatEvery = 2;
    private const int IntroSteps = 66;
    private const int RoundOverSteps = 165;
    private const int MatchOverSteps = 210;
    private const int RevealAt = 40;
    private const int TextAt = 75;

    private static readonly Color[] PlayerColors = { Color.Empty, Color.FromArgb(40, 230, 120), Color.FromArgb(255, 180, 30) };

    private readonly SalvoMode mode;
    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly Seat[] seats = { null!, new(), new() };
    private readonly SalvoSea[] seas = new SalvoSea[3];
    private SalvoAi? ai;

    // Effects. Particles, rings and shake are in screen coordinates; pop-ups are in each player's own view.
    private readonly Particles particles = new(gravity: 0f, maxParticles: 500);
    private readonly FloatingText[] pops = { null!, new(), new() };
    private readonly ScreenShake shake = new();
    private readonly HitStop hitStop = new();
    private readonly ScreenFlash flash = new();
    private readonly List<Ring> rings = new();

    private readonly List<Shell> shells = new();
    // Per viewer: when each cell of the sea they're attacking was hit, or turned up as miss or clear (-1: never).
    private readonly int[][] hitAt = { null!, new int[100], new int[100] };
    private readonly int[][] markAt = { null!, new int[100], new int[100] };
    private readonly Dictionary<Ship, int> sunkAt = new();

    private double lastMs = double.NaN;
    private double accumulatedMs;
    private int step;
    private int phaseAt;
    private int pick = 1;
    private int round;
    private readonly int[] wins = new int[3];
    private int roundWinner;

    private sealed record Shell(int Player, int X, int Y, int At);

    private sealed class Seat
    {
        public int X = 4, Y = 5;
        public int Reload, Sonar;
        public bool Left, Right, Up, Down;
        public bool RedWas, BlueWas, GreenWas = true;   // The menu starts games with Green.
        public bool PendingFire, PendingSonar;
        public int HeldDx, HeldDy, HeldSteps;
        public int BumpUntil;
        public readonly List<(int X, int Y, int Count, int At)> Soundings = new();
        public int Shots, PickHeld;
        // The computer's aim.
        public (int X, int Y)? AiTarget;
        public bool AiSonar;
        public int AiArrivedAt = -1, AiMovedAt;
        // Button lights, written only when they change.
        public (bool Red, bool Blue, bool Green)? LightShown;
        public int LightWrittenAt = int.MinValue;
    }

    /// <param name="level">Against the computer: skip the picker and play at this level.</param>
    /// <param name="fleets">Test hook: the seas for player 1's and player 2's fleets in round 1.</param>
    public SalvoRushGame(SalvoMode mode = SalvoMode.Versus, SalvoLevel? level = null, Func<double>? clockMs = null,
        Random? random = null, (SalvoSea P1, SalvoSea P2)? fleets = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        if (mode == SalvoMode.VsComputer && level == null)
        {
            Phase = SalvoPhase.Pick;
            return;
        }
        if (level != null) pick = (int)level.Value;
        StartMatch(fleets);
    }

    public GameOverState State { get; private set; } = GameOverState.None;

    // Read-only views, for tests and tools.
    public SalvoPhase Phase { get; private set; }
    public SalvoMode Mode => mode;
    public SalvoLevel? Level => ai?.Level;
    public int PickIndex => pick;
    public int Steps => step;
    public int Round => round;
    public int Wins(int player) => wins[player];
    public int MatchWinner => wins[1] >= RoundsToWin ? 1 : wins[2] >= RoundsToWin ? 2 : 0;
    /// <summary>The sea player <paramref name="player"/> is firing at: the other player's fleet.</summary>
    public SalvoSea Target(int player) => seas[3 - player];
    public (int X, int Y) Cursor(int player) => (seats[player].X, seats[player].Y);
    public int ShotsFired(int player) => seats[player].Shots;
    public bool CanFire(int player) => Phase == SalvoPhase.Play && seats[player].Reload == 0;
    public bool SonarReady(int player) => Phase == SalvoPhase.Play && seats[player].Sonar == 0;
    public bool CanPick(int player) => Phase == SalvoPhase.Pick && player == 1;
    public bool IsComputer(int player) => mode == SalvoMode.VsComputer && player == 2;
    public bool ShellInFlight(int player) => shells.Any(s => s.Player == player);

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => PlayerInput(1, console);

    // Player 2's half is drawn turned round in its own coordinates, so their stick needs no turning.
    public void Handle2PInput(IPlayerConsole console) => PlayerInput(2, console);

    private void PlayerInput(int player, IPlayerConsole console)
    {
        var seat = seats[player];
        var active = CanPick(player) || Phase == SalvoPhase.Play && !IsComputer(player);
        if (active)
        {
            // Only seats that can act are read: each controller read is a slow I2C transfer.
            var stick = console.ReadJoystick();
            var buttons = console.ReadButtons();
            seat.Left = stick.IsLeft();
            seat.Right = stick.IsRight();
            seat.Up = stick.IsUp();
            seat.Down = stick.IsDown();
            var red = buttons.IsRedPushed();
            var blue = buttons.IsBluePushed();
            var green = buttons.IsGreenPushed();
            if (red && !seat.RedWas || green && !seat.GreenWas && Phase == SalvoPhase.Pick) seat.PendingFire = true;
            if (blue && !seat.BlueWas) seat.PendingSonar = true;
            seat.RedWas = red;
            seat.BlueWas = blue;
            seat.GreenWas = green;
        }
        else
        {
            // Not read: the stick lets go, and the buttons keep their last state, so a press still held
            // when play starts doesn't count but a fresh one on the first frame does.
            seat.Left = seat.Right = seat.Up = seat.Down = false;
        }

        var light = IsComputer(player) ? (false, false, false)
            : CanPick(player) ? (true, false, true)
            : (CanFire(player) && !ShellInFlight(player), SonarReady(player), false);
        if (light == seat.LightShown && step - seat.LightWrittenAt < StepsPerSecond / 2) return;
        console.LightButtons(red: light.Item1, green: light.Item3, blue: light.Item2, yellow: false);
        seat.LightShown = light;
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
        pops[1].Update();
        pops[2].Update();
        shake.Update();
        foreach (var r in rings) r.Update();
        rings.RemoveAll(r => !r.Active);

        switch (Phase)
        {
            case SalvoPhase.Pick:
                PickStep();
                break;
            case SalvoPhase.Intro:
                if (step - phaseAt >= IntroSteps) SetPhase(SalvoPhase.Play);
                break;
            case SalvoPhase.Play:
                PlayStep();
                break;
            case SalvoPhase.RoundOver:
                RoundOverStep();
                break;
            case SalvoPhase.MatchOver:
                MatchOverStep();
                break;
        }
    }

    private void SetPhase(SalvoPhase phase)
    {
        Phase = phase;
        phaseAt = step;
    }

    // ---------- Picker ----------

    private void PickStep()
    {
        var seat = seats[1];
        var dy = (seat.Down ? 1 : 0) - (seat.Up ? 1 : 0);
        var dx = (seat.Right ? 1 : 0) - (seat.Left ? 1 : 0);
        var d = dy != 0 ? dy : dx;
        if (d != 0 && seat.PickHeld == 0)
        {
            var was = pick;
            pick = Math.Clamp(pick + d, 0, 2);
            if (pick != was) Sfx.Play(Sfx.Tick);
            particles.Burst(14, PickY(pick) + 1, 36, 3, Color.FromArgb(60, 140, 220), 6);
        }
        seat.PickHeld = d;
        seat.PendingSonar = false;
        if (!seat.PendingFire) return;
        seat.PendingFire = false;
        Sfx.Play(Sfx.Select);
        rings.Add(new Ring(32, PickY(pick) + 2, 1.4f, 40) { Color = PlayerColors[1], AltColor = Color.FromArgb(20, 80, 160) });
        flash.Start(3, Color.FromArgb(10, 30, 60));
        StartMatch(null);
    }

    internal static int PickY(int index) => 29 + index * 9;

    // ---------- Rounds ----------

    private void StartMatch((SalvoSea P1, SalvoSea P2)? fleets)
    {
        if (mode == SalvoMode.VsComputer) ai = new SalvoAi((SalvoLevel)pick, new Random(random.Next()));
        round = 0;
        wins[1] = wins[2] = 0;
        StartRound(fleets);
    }

    private void StartRound((SalvoSea P1, SalvoSea P2)? fleets = null)
    {
        round++;
        seas[1] = fleets?.P1 ?? new SalvoSea(random);
        seas[2] = fleets?.P2 ?? new SalvoSea(random);
        for (var p = 1; p <= 2; p++)
        {
            Array.Fill(hitAt[p], -1);
            Array.Fill(markAt[p], -1);
            var s = seats[p];
            s.X = 4;
            s.Y = 5;
            s.Reload = 0;
            s.Sonar = 0;
            s.Soundings.Clear();
            s.PendingFire = s.PendingSonar = false;
            s.AiTarget = null;
            pops[p].Clear();
        }
        sunkAt.Clear();
        shells.Clear();
        ai?.Reset();
        SetPhase(SalvoPhase.Intro);
    }

    private void EndRound(int winner)
    {
        roundWinner = winner;
        wins[winner]++;
        shells.Clear();
        hitStop.Trigger(6);
        flash.Start(4, ColorFxDim(PlayerColors[winner], 0.25f));
        shake.Start(14, 2);
        SetPhase(SalvoPhase.RoundOver);
    }

    private void RoundOverStep()
    {
        var t = step - phaseAt;
        // The beaten fleet goes up ship by ship.
        if (t is >= 6 and < 60 && t % 5 == 1)
        {
            var sea = Target(roundWinner);
            var ship = sea.Ships[(t / 5) % sea.Ships.Count];
            var (cx, cy) = ship.Cells().ElementAt(random.Next(ship.Length));
            Explode(roundWinner, cx, cy, 10);
        }
        if (t < RoundOverSteps) return;
        if (MatchWinner != 0) SetPhase(SalvoPhase.MatchOver);
        else StartRound();
    }

    private void MatchOverStep()
    {
        var t = step - phaseAt;
        if (t % 9 == 0 && t < MatchOverSteps - 30)
        {
            // Fireworks over the winner's half.
            var (x, y) = ScreenOf(MatchWinner, random.Next(8, 56), random.Next(34, 60));
            var c = random.Next(3) switch { 0 => PlayerColors[MatchWinner], 1 => Color.White, _ => Color.FromArgb(255, 90, 40) };
            rings.Add(new Ring(x, y, 0.9f, 7) { Color = c, AltColor = ColorFxDim(c, 0.4f) });
            for (var i = 0; i < 14; i++)
            {
                var a = i * MathF.Tau / 14;
                particles.Add(x, y, MathF.Cos(a) * 0.9f, MathF.Sin(a) * 0.9f, c, 18);
            }
        }
        if (t >= MatchOverSteps && State == GameOverState.None)
            State = MatchWinner == 1 ? GameOverState.Player1Wins : GameOverState.Player2Wins;
    }

    // ---------- Play ----------

    private void PlayStep()
    {
        for (var p = 1; p <= 2; p++)
        {
            var seat = seats[p];
            if (seat.Reload > 0) seat.Reload--;
            if (seat.Sonar > 0) seat.Sonar--;
            if (IsComputer(p)) ComputerStep(p);
            else HumanStep(p);
        }

        for (var i = 0; i < shells.Count && Phase == SalvoPhase.Play; i++)
        {
            var s = shells[i];
            if (step - s.At < FlightSteps) continue;
            shells.RemoveAt(i--);
            Impact(s);
        }

        // Burning wrecks smoke.
        if (Phase == SalvoPhase.Play && step % 4 == 0)
            for (var p = 1; p <= 2; p++)
                foreach (var (hx, hy) in SalvoAi.OpenHits(Target(p)))
                    if (random.Next(3) == 0)
                    {
                        var (lx, ly) = CellCentre(hx, hy);
                        Emit(p, lx, ly - 1, (float)(random.NextDouble() * 0.3 - 0.15), -0.25f, Color.FromArgb(70, 60, 60), 20);
                    }
    }

    private void HumanStep(int p)
    {
        var seat = seats[p];
        var dx = (seat.Right ? 1 : 0) - (seat.Left ? 1 : 0);
        var dy = (seat.Down ? 1 : 0) - (seat.Up ? 1 : 0);
        if (dx != seat.HeldDx || dy != seat.HeldDy)
        {
            seat.HeldDx = dx;
            seat.HeldDy = dy;
            seat.HeldSteps = 0;
            Nudge(seat, dx, dy);
        }
        else if (dx != 0 || dy != 0)
        {
            seat.HeldSteps++;
            if (seat.HeldSteps >= RepeatDelay && (seat.HeldSteps - RepeatDelay) % RepeatEvery == 0) Nudge(seat, dx, dy);
        }
        if (seat.PendingFire)
        {
            seat.PendingFire = false;
            Fire(p);
        }
        if (seat.PendingSonar)
        {
            seat.PendingSonar = false;
            Ping(p);
        }
    }

    private static void Nudge(Seat seat, int dx, int dy, bool quiet = false)
    {
        var (ox, oy) = (seat.X, seat.Y);
        seat.X = Math.Clamp(seat.X + dx, 0, SalvoSea.Size - 1);
        seat.Y = Math.Clamp(seat.Y + dy, 0, SalvoSea.Size - 1);
        if (!quiet && (ox != seat.X || oy != seat.Y)) Sfx.Play(Sfx.Tick);
    }

    private (int Move, int Pause) AiPace => ai!.Level switch
    {
        SalvoLevel.Easy => (5, 24),
        SalvoLevel.Normal => (4, 16),
        _ => (2, 6),
    };

    private void ComputerStep(int p)
    {
        var seat = seats[p];
        var sea = Target(p);
        if (seat.AiTarget is { } aim && !seat.AiSonar && !sea.CanFireAt(aim.X, aim.Y)) seat.AiTarget = null;
        if (seat.AiTarget == null)
        {
            var spot = seat.Sonar == 0 ? ai!.SonarSpot(sea) : null;
            seat.AiSonar = spot != null;
            seat.AiTarget = spot ?? ai!.ChooseTarget(sea);
            seat.AiArrivedAt = -1;
        }
        var (tx, ty) = seat.AiTarget.Value;
        var (move, pause) = AiPace;
        if (seat.X != tx || seat.Y != ty)
        {
            if (step - seat.AiMovedAt < move) return;
            seat.AiMovedAt = step;
            Nudge(seat, Math.Sign(tx - seat.X), Math.Sign(ty - seat.Y), quiet: true);
            return;
        }
        if (seat.AiArrivedAt < 0) seat.AiArrivedAt = step;
        if (step - seat.AiArrivedAt < pause) return;
        if (seat.AiSonar)
        {
            if (seat.Sonar > 0) return;
            Ping(p);
            seat.AiTarget = null;
        }
        else if (seat.Reload == 0 && !ShellInFlight(p))
        {
            Fire(p);
            seat.AiTarget = null;
        }
    }

    private void Fire(int p)
    {
        var seat = seats[p];
        if (seat.Reload > 0 || ShellInFlight(p)) return;
        if (!Target(p).CanFireAt(seat.X, seat.Y))
        {
            seat.BumpUntil = step + 6;
            if (!IsComputer(p)) Sfx.Play(Sfx.Error);
            return;
        }
        Sfx.Play(SalvoSounds.Whistle, pitch: IsComputer(p) ? 0.85f : 1);
        shells.Add(new Shell(p, seat.X, seat.Y, step));
        seat.Reload = ReloadSteps;
        seat.Shots++;
        // Muzzle flash at the player's edge.
        for (var i = 0; i < 6; i++)
            Emit(p, 32, 63, (float)(random.NextDouble() - 0.5), -(float)(random.NextDouble() * 0.8 + 0.2), Color.FromArgb(255, 220, 140), 6);
    }

    private void Impact(Shell s)
    {
        var p = s.Player;
        var sea = Target(p);
        var cleared = new List<(int X, int Y)>();
        var result = sea.Fire(s.X, s.Y, out var ship, cleared);
        var (lx, ly) = CellCentre(s.X, s.Y);
        var i = s.Y * SalvoSea.Size + s.X;
        switch (result)
        {
            case FireResult.Wasted:
                Emit(p, lx, ly, 0, -0.3f, Color.Gray, 8);
                break;
            case FireResult.Miss:
                Sfx.Play(Sfx.Splash, 0.8f);
                markAt[p][i] = step;
                var (sx, sy) = ScreenOf(p, lx, ly);
                rings.Add(new Ring(sx, sy, 0.45f, 3.2f) { Color = Color.FromArgb(150, 200, 255), AltColor = Color.FromArgb(30, 70, 140) });
                for (var k = 0; k < 6; k++)
                {
                    var a = k * MathF.Tau / 6 + (float)random.NextDouble();
                    Emit(p, lx, ly, MathF.Cos(a) * 0.5f, MathF.Sin(a) * 0.5f, Color.FromArgb(120, 170, 230), 7);
                }
                break;
            case FireResult.Hit:
                hitAt[p][i] = step;
                Sfx.Play(Sfx.Hit);
                Explode(p, s.X, s.Y, 14);
                shake.Start(4);
                hitStop.Trigger(2);
                Pop(p, lx, ly - 6, "HIT", Color.FromArgb(255, 140, 20));
                break;
            case FireResult.Sunk:
                hitAt[p][i] = step;
                sunkAt[ship!] = step;
                Sfx.Play(Sfx.Explosion, 0.8f);
                Sfx.Play(SalvoSounds.Sunk);
                foreach (var (cx, cy) in ship!.Cells()) Explode(p, cx, cy, 10);
                var (mx, my) = CellCentre(ship.X + (ship.W - 1) / 2f, ship.Y + (ship.H - 1) / 2f);
                var (rx, ry) = ScreenOf(p, mx, my);
                rings.Add(new Ring(rx, ry, 0.8f, 11) { Color = Color.FromArgb(255, 60, 30), AltColor = Color.FromArgb(255, 200, 60) });
                shake.Start(10, 2);
                hitStop.Trigger(5);
                flash.Start(2, Color.FromArgb(50, 8, 0));
                Pop(p, mx, my - 6, "SUNK", Color.FromArgb(255, 60, 40), 40);
                foreach (var (cx, cy) in cleared)
                    markAt[p][cy * SalvoSea.Size + cx] = step + 4 + 2 * (Math.Abs(cx - s.X) + Math.Abs(cy - s.Y));
                if (sea.AllSunk) EndRound(p);
                break;
        }
    }

    private void Ping(int p)
    {
        var seat = seats[p];
        if (seat.Sonar > 0) return;
        var sea = Target(p);
        var cleared = new List<(int X, int Y)>();
        var count = sea.Sonar(seat.X, seat.Y, cleared);
        seat.Sonar = SonarSteps;
        Sfx.Play(SalvoSounds.Sonar, count > 0 ? 1.1f : 0.8f, count > 0 ? 1.15f : 1);
        seat.Soundings.Add((seat.X, seat.Y, count, step));
        ai?.Heard(seat.X, seat.Y, count);
        var (lx, ly) = CellCentre(seat.X, seat.Y);
        var (sx, sy) = ScreenOf(p, lx, ly);
        rings.Add(new Ring(sx, sy, 0.5f, 6) { Color = Color.FromArgb(40, 240, 255), AltColor = Color.FromArgb(0, 90, 120) });
        rings.Add(new Ring(sx, sy, 0.3f, 4) { Color = Color.FromArgb(0, 160, 200), AltColor = Color.FromArgb(0, 50, 70) });
        Pop(p, lx, ly - 9, count.ToString(), count > 0 ? Color.FromArgb(60, 240, 255) : Color.FromArgb(110, 130, 150), 36);
        foreach (var (cx, cy) in cleared)
            markAt[p][cy * SalvoSea.Size + cx] = step + 3 + 3 * Math.Max(Math.Abs(cx - seat.X), Math.Abs(cy - seat.Y));
    }

    // ---------- Effects helpers ----------

    /// <summary>A fiery burst on a cell of the sea <paramref name="viewer"/> is attacking.</summary>
    private void Explode(int viewer, int cx, int cy, int count)
    {
        var (lx, ly) = CellCentre(cx, cy);
        for (var k = 0; k < count; k++)
        {
            var a = (float)(random.NextDouble() * MathF.Tau);
            var v = (float)(random.NextDouble() * 0.9 + 0.2);
            var c = random.Next(3) switch
            {
                0 => Color.FromArgb(255, 230, 120),
                1 => Color.FromArgb(255, 120, 10),
                _ => Color.FromArgb(220, 40, 10),
            };
            Emit(viewer, lx, ly, MathF.Cos(a) * v, MathF.Sin(a) * v, c, 10 + random.Next(10));
        }
    }

    /// <summary>A particle given in <paramref name="viewer"/>'s own coordinates.</summary>
    private void Emit(int viewer, float lx, float ly, float vx, float vy, Color color, int life)
    {
        var (x, y) = ScreenOf(viewer, lx, ly);
        if (viewer == 2) { vx = -vx; vy = -vy; }
        particles.Add(x, y, vx, vy, color, life);
    }

    private void Pop(int viewer, float lx, float ly, string text, Color color, int life = 30)
    {
        if (IsComputer(viewer)) return;
        pops[viewer].Add(text, lx, Math.Clamp(ly, 33, 58), color, life);
    }

    private static (float X, float Y) ScreenOf(int viewer, float lx, float ly) => viewer == 1 ? (lx, ly) : (63 - lx, 63 - ly);

    private static Color ColorFxDim(Color c, float f) => ColorFx.Dim(c, f);
}
