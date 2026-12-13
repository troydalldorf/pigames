using System.Drawing;
using System.Numerics;
using Core;
using Core.Effects;
using Core.Inputs;
using Core.Scores;
using Core.Sounds;

namespace LaserLab;

public enum LabPhase { Briefing, Play, Powered, Finished }

/// <summary>Rotate optical components until every receiver has the right light. No timer:
/// experiment freely, undo, or buy a hint with score. 30 fixed updates/sec, via the cabinet runner.
/// P2 shares the same bench and steers from the opposite side of the actual cabinet.</summary>
public sealed partial class LaserLabGame : IDuoPlayableGameElement, IOwnButtonLights, IHighScoreGame
{
    public const int StepsPerSecond = 30;
    private const int ClearSteps = 85, FinishSteps = 100;
    private readonly bool coop;
    private readonly Seat[] seats = { new(), new() };
    private readonly Stack<uint> history = new();
    private int step, phaseAt, levelIndex, moves, hints, score, lastAward, optimal;
    private uint mask;
    private int changedAt = -100, changedCell = -1, hintAt = -100, hintCell = -1;
    private int litSince = -1;
    private BeamTrace trace = null!;
    private IReadOnlyList<Ray> previousRays = Array.Empty<Ray>();
    private readonly Particles particles = new(0.015f, 160);
    private readonly List<Ring> rings = new();
    private readonly Sweep sweep = new();
    private int lastActionStep = -1;
    private int lastActionCell = -1;
    private static readonly Sound FlipSound = Sound.Tone(Wave.Triangle, 1350, 650, .055, .18f, .003, 2)
        .With(Sound.Noise(.04, 4500, 1800, .06f)).Named("laser lab flip");
    private static readonly Sound ChargeSound = Sound.Notes("E5:0.5 B5:0.5 E6:1", .055, Wave.Triangle, .22f, .8).Named("laser lab charge");

    private sealed class Seat
    {
        public Cell Cursor;
        public Buttons Previous = Buttons.Green | Buttons.Blue | Buttons.Red;
        public JoystickDirection Direction;
        public int RepeatAt;
        public (bool Red, bool Green, bool Blue, bool Yellow)? Lights;
        public int LightsAt = -100;
    }

    public LaserLabGame(bool coop = false)
    {
        this.coop = coop;
        Load(0);
        Enter(LabPhase.Briefing);
    }

    public LabLevel Level => LabCampaign.Levels[levelIndex];
    public LabPhase Phase { get; private set; }
    public int LevelIndex => levelIndex;
    public uint Mask => mask;
    public BeamTrace Trace => trace;
    public int Moves => moves;
    public int Hints => hints;
    public int Score => score;
    public Cell Cursor(int player) => seats[player - 1].Cursor;
    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => coop ? "laser-lab-coop" : "laser-lab-1p";
    public string HighScoreTitle => "LASER LAB";
    public int FinalScore => score;

    private int PhaseSteps => step - phaseAt;

    private void Load(int index)
    {
        levelIndex = index;
        mask = Level.InitialMask;
        trace = Optics.Trace(Level, mask);
        previousRays = Array.Empty<Ray>();
        history.Clear();
        moves = hints = 0;
        var solution = Optics.NearestSolution(Level, mask);
        optimal = solution is uint m ? BitOperations.PopCount(m ^ mask) : 0;
        seats[0].Cursor = Cell.At(Level.Adjustable[0]);
        seats[1].Cursor = Cell.At(Level.Adjustable[^1]);
        changedAt = hintAt = -100;
        changedCell = hintCell = -1;
        lastActionStep = lastActionCell = -1;
        litSince = -1;
        particles.Clear(); rings.Clear();
        sweep.Start(7, 55, 24);
    }

    private void Enter(LabPhase phase)
    {
        Phase = phase; phaseAt = step;
    }

    public void HandleInput(IPlayerConsole console) => Input(0, console);
    public void Handle2PInput(IPlayerConsole console)
    {
        if (coop) Input(1, new PlayerConsoleInversionDecorator(console));
        else
        {
            // The runner polls both seats for duo-capable games. Don't leave unused buttons lit.
            if (seats[1].Lights != (false, false, false, false) || step - seats[1].LightsAt >= 30)
            {
                console.LightButtons(false, false, false, false);
                seats[1].Lights = (false, false, false, false);
                seats[1].LightsAt = step;
            }
        }
    }

    private void Input(int p, IPlayerConsole console)
    {
        var seat = seats[p];
        var buttons = console.ReadButtons();
        var press = buttons & ~seat.Previous;
        seat.Previous = buttons;
        var stick = console.ReadJoystick();
        var dir = stick.IsUp() ? JoystickDirection.Up : stick.IsDown() ? JoystickDirection.Down :
            stick.IsLeft() ? JoystickDirection.Left : stick.IsRight() ? JoystickDirection.Right : JoystickDirection.None;

        if (Phase == LabPhase.Briefing)
        {
            if (press.IsGreenPushed()) { Enter(LabPhase.Play); Sfx.Play(Sfx.Select); }
        }
        else if (Phase == LabPhase.Play)
        {
            if (dir != JoystickDirection.None && (dir != seat.Direction || step >= seat.RepeatAt))
            {
                var c = seat.Cursor;
                seat.Cursor = new Cell(Math.Clamp(c.X + (dir == JoystickDirection.Right ? 1 : dir == JoystickDirection.Left ? -1 : 0), 0, LabLevel.Width - 1),
                    Math.Clamp(c.Y + (dir == JoystickDirection.Down ? 1 : dir == JoystickDirection.Up ? -1 : 0), 0, LabLevel.Height - 1));
                seat.RepeatAt = step + (dir != seat.Direction ? 9 : 4);
                if (seat.Cursor != c) Sfx.Play(Sfx.Tick, .45f);
            }
            if (press.IsRedPushed()) Undo();
            else if (press.IsBluePushed()) Hint(seat);
            else if (press.IsGreenPushed()) Flip(seat.Cursor.Index);
        }
        else if (Phase == LabPhase.Powered && PhaseSteps >= 36 && press.IsGreenPushed()) Advance();
        seat.Direction = dir;

        var canFlip = Phase == LabPhase.Play && Level.BitAt(seat.Cursor.Index) >= 0;
        var lights = (Phase == LabPhase.Play && history.Count > 0,
            canFlip || Phase == LabPhase.Briefing || (Phase == LabPhase.Powered && PhaseSteps >= 36),
            Phase == LabPhase.Play, p == 0);
        if (seat.Lights != lights || step - seat.LightsAt >= 30)
        {
            console.LightButtons(lights.Item1, lights.Item2, lights.Item3, lights.Item4);
            seat.Lights = lights;
            seat.LightsAt = step;
        }
    }

    private void Flip(int cell, bool hint = false)
    {
        var bit = Level.BitAt(cell);
        if (bit < 0) { Sfx.Play(Sfx.Error, .55f); return; }
        // Two people can work on different optics in a step, but a simultaneous hit on the same
        // optic is one click rather than two canceling each other out.
        if (lastActionStep == step && lastActionCell == cell) return;
        lastActionStep = step; lastActionCell = cell;
        history.Push(mask);
        mask ^= 1u << bit;
        moves++;
        if (hint) hints++;
        changedAt = step; changedCell = cell;
        Burst(Cell.At(cell), hint ? Gold : Glass, 8, 4);
        Sfx.Play(FlipSound, .8f, Level.TileAt(cell, mask).Backslash ? .85f : 1.1f);
        Retrace();
    }

    private void Hint(Seat seat)
    {
        var best = Optics.NearestSolution(Level, mask);
        if (best is not uint solution || solution == mask) return;
        var diff = solution ^ mask;
        var bit = BitOperations.TrailingZeroCount(diff);
        var cell = Level.Adjustable[bit];
        seat.Cursor = Cell.At(cell);
        hintAt = step; hintCell = cell;
        Flip(cell, true);
    }

    private void Undo()
    {
        if (!history.TryPop(out var before)) { Sfx.Play(Sfx.Error, .45f); return; }
        // Undo doesn't erase the move or hint cost; score rewards efficient experiments.
        var diff = mask ^ before;
        if (diff != 0) { changedCell = Level.Adjustable[BitOperations.TrailingZeroCount(diff)]; changedAt = step; }
        mask = before;
        Sfx.Play(Sfx.Back, .6f);
        Retrace();
    }

    private void Retrace()
    {
        var old = trace;
        previousRays = old.Rays;
        trace = Optics.Trace(Level, mask);
        foreach (var i in trace.Powered)
        {
            if (old.Powered.Contains(i)) continue;
            Burst(Cell.At(i), BeamColor(Level.TileAt(i).Band), 17, 9);
            Sfx.Play(ChargeSound, .75f);
        }
        litSince = trace.Solved ? step : -1;
    }

    private void Burst(Cell c, Color color, int count, int radius)
    {
        var (x, y) = Centre(c);
        rings.Add(new Ring(x, y, .6f, radius) { Color = color, AltColor = ColorFx.Dim(color, .35f) });
        for (var i = 0; i < count; i++)
        {
            var a = i * MathF.Tau / count;
            var speed = .35f + (i % 5) * .15f;
            particles.Add(x, y, MathF.Cos(a) * speed, MathF.Sin(a) * speed, i % 4 == 0 ? Color.White : color, 13 + i % 10);
        }
    }

    public void Update()
    {
        step++;
        particles.Update(); sweep.Update();
        foreach (var r in rings) r.Update();
        rings.RemoveAll(r => !r.Active);
        if (Phase == LabPhase.Play && litSince >= 0 && step - litSince >= 12)
        {
            lastAward = Math.Max(100, 1000 - Math.Max(0, moves - optimal) * 45 - hints * 180);
            score += lastAward;
            Enter(LabPhase.Powered);
            sweep.Start(7, 56, 32, 5);
            foreach (var i in trace.Powered) Burst(Cell.At(i), BeamColor(Level.TileAt(i).Band), 22, 15);
            Sfx.Play(Sfx.LevelUp);
        }
        else if (Phase == LabPhase.Powered && PhaseSteps >= ClearSteps) Advance();
        else if (Phase == LabPhase.Finished && PhaseSteps >= FinishSteps)
            State = coop ? GameOverState.TeamWins : GameOverState.ScoreComplete;
    }

    private void Advance()
    {
        if (levelIndex + 1 == LabCampaign.Levels.Count)
        {
            Enter(LabPhase.Finished);
            Sfx.Play(Sfx.BigClear);
            return;
        }
        Load(levelIndex + 1);
        Enter(LabPhase.Play);
    }
}
