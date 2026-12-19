using System.Drawing;
using Core;
using Core.Effects;
using Core.Inputs;
using Core.Scores;
using Core.Sounds;

namespace LaserLab;

public enum LabPhase { Briefing, Play, Powered, Finished }

/// <summary>
/// An optics placement puzzle. Each chamber starts with only its fixtures: coloured emitters, targets that want an
/// exact mix of light through their window, keep-dark sensors and walls. The player builds the light path from a
/// limited tray of mirrors, splitters and colour filters. No timer; hints cost score. 30 fixed updates a second
/// via the cabinet runner. In co-op both seats share the bench and tray; P2 sits opposite, so their stick is turned.
/// </summary>
public sealed partial class LaserLabGame : IDuoPlayableGameElement, IOwnButtonLights, IHighScoreGame, IPauseHint
{
    public const int StepsPerSecond = 30;
    public const int HintCost = 250;
    /// <summary>Search budget for a hint's solver run: a few milliseconds on a desktop, well under a frame or two on the Pi.</summary>
    public const int HintNodes = 120_000;
    /// <summary>Steps Blue must be held to buy a hint; a shorter tap picks the next tray part.</summary>
    public const int HoldSteps = 14;
    private const int SettleSteps = 14, PoweredSteps = 96, FinishSteps = 140, IntroSteps = 75;
    private readonly bool coop;
    private readonly Seat[] seats = { new(Color.FromArgb(150, 255, 190)), new(Color.FromArgb(255, 200, 80)) };
    private Piece[] bench = null!;
    private readonly int[] tray = new int[5];
    private Part[] slots = Array.Empty<Part>();
    private int step, phaseAt, levelIndex, actions, hints, score, lastAward, startLab, labChoice;
    private int litSince = -1, introUntil, hintAt = -100, hintCell = -1, alarmAt = -100;
    private int changedAt = -100, changedCell = -1, lastActionStep = -1, lastActionCell = -1;
    private readonly int unlockedLab;
    private readonly bool persist;
    private BeamTrace trace = null!;
    private IReadOnlyList<Ray> previousRays = Array.Empty<Ray>();
    private readonly Particles particles = new(0.012f, 200);
    private readonly List<Ring> rings = new();
    private readonly Sweep sweep = new();
    private readonly MusicLoop music = new();

    private static readonly Sound PlaceSound = Sound.Tone(Wave.Triangle, 520, 260, .06, .26f, 2)
        .With(Sound.Noise(.03, 6000, 2500, .08f)).Named("laser lab place");
    private static readonly Sound TurnSound = Sound.Tone(Wave.Triangle, 1350, 700, .05, .2f, 2)
        .With(Sound.Noise(.03, 4500, 1800, .05f)).Named("laser lab turn");
    private static readonly Sound LiftSound = Sound.Tone(Wave.Triangle, 300, 640, .07, .22f, 2).Named("laser lab lift");
    private static readonly Sound LockSound = Sound.Notes("E5:0.5 B5:0.5 E6:1", .05, Wave.Triangle, .2f, .8).Named("laser lab lock");
    private static readonly Sound AlarmSound = Sound.Tone(Wave.Square, 880, 660, .09, .16f, 1).Then(Sound.Tone(Wave.Square, 880, 660, .09, .14f, 1)).Named("laser lab alarm");
    private static readonly Sound HintSound = Sound.Notes("G5:0.5 D6:1", .06, Wave.Triangle, .2f, .8).Named("laser lab hint");

    private sealed class Seat(Color color)
    {
        public readonly Color Color = color;
        public Cell Cursor;
        public int Slot;
        public bool Back;
        public Buttons Previous = Buttons.Green | Buttons.Blue | Buttons.Red;
        public JoystickDirection Direction;
        public int RepeatAt, BlueSince = -1, MovedAt;
        public bool BlueUsed;
        public (bool, bool, bool, bool)? Lights;
        public int LightsAt = -100;
    }

    /// <param name="coop">Two players share one bench.</param>
    /// <param name="useSavedProgress">Offer the labs already reached as starting points and save newly opened ones
    /// beside the high scores (the arcade does; scripted tests that warp about don't).</param>
    public LaserLabGame(bool coop = false, bool useSavedProgress = true)
    {
        this.coop = coop;
        persist = useSavedProgress;
        unlockedLab = useSavedProgress ? LoadUnlocked() : 1;
        labChoice = unlockedLab;
        Load(0);
        Enter(LabPhase.Briefing);
    }

    public LabLevel Level => LabCampaign.Levels[levelIndex];
    public LabPhase Phase { get; private set; }
    public int LevelIndex => levelIndex;
    public BeamTrace Trace => trace;
    public IReadOnlyList<Piece> Bench => bench;
    public IReadOnlyList<int> TrayLeft => tray;
    public IReadOnlyList<Part> Slots => slots;
    public int Actions => actions;
    public int Hints => hints;
    public int Score => score;
    public int LastAward => lastAward;
    public int UnlockedLab => unlockedLab;
    public int LabChoice => labChoice;
    public int StartLab => startLab;
    public Cell Cursor(int player) => seats[player - 1].Cursor;
    public Part? Selected(int player) => slots.Length == 0 ? null : slots[seats[player - 1].Slot];
    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => coop ? "laser-lab-coop" : "laser-lab-1p";
    public string HighScoreTitle => "LASER LAB";
    public int FinalScore => score;
    public string HintLabel => $"BLUE: HINT -{HintCost}";
    public void TakeHint() { if (Phase == LabPhase.Play) Hint(seats[0]); }
    private int PhaseSteps => step - phaseAt;
    private int PartsPlaced => Enumerable.Range(0, LabLevel.Cells).Count(i => bench[i] is { IsPart: true, Fixed: false });

    // ---------- Progress ----------

    private static string UnlockFile => Path.Combine(Path.GetDirectoryName(HighScoreTable.Directory)!, "laser-lab-lab.txt");

    private static int LoadUnlocked()
    {
        try
        {
            return File.Exists(UnlockFile) && int.TryParse(File.ReadAllText(UnlockFile).Trim(), out var l)
                ? Math.Clamp(l, 1, LabCampaign.Labs.Count) : 1;
        }
        catch (Exception) { return 1; }
    }

    private void SaveUnlocked(int lab)
    {
        if (!persist || lab <= LoadUnlocked()) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(UnlockFile)!);
            File.WriteAllText(UnlockFile, lab.ToString());
        }
        catch (Exception e) { Console.WriteLine($"Laser Lab: couldn't save the lab reached: {e.Message}"); }
    }

    // ---------- Chambers ----------

    private void Load(int index)
    {
        levelIndex = index;
        bench = Level.EmptyBench();
        for (var i = 0; i < 5; i++) tray[i] = Level.Tray[i];
        slots = Enumerable.Range(0, 5).Where(i => tray[i] > 0).Select(i => (Part)i).ToArray();
        trace = Optics.Trace(Level, bench);
        previousRays = Array.Empty<Ray>();
        actions = hints = 0;
        litSince = -1;
        hintAt = changedAt = alarmAt = -100;
        hintCell = changedCell = lastActionCell = lastActionStep = -1;
        seats[0].Cursor = new Cell(LabLevel.Width / 2, LabLevel.Height - 1);
        seats[1].Cursor = new Cell(LabLevel.Width / 2, 0);
        foreach (var s in seats) { s.Slot = 0; s.Back = false; }
        particles.Clear(); rings.Clear();
        introUntil = step + IntroSteps;
        sweep.Start(6, 55, 26);
    }

    private void Enter(LabPhase phase) { Phase = phase; phaseAt = step; }

    private void Begin()
    {
        startLab = labChoice;
        Load(LabCampaign.FirstOf(labChoice));
        Enter(LabPhase.Play);
        Sfx.Play(Sfx.Select);
    }

    /// <summary>Jumps straight into a chamber, for sims and tests.</summary>
    public void Warp(int index)
    {
        startLab = LabCampaign.LabOf(index);
        Load(index);
        Enter(LabPhase.Play);
    }

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => Input(0, console);

    public void Handle2PInput(IPlayerConsole console)
    {
        if (coop) { Input(1, new PlayerConsoleInversionDecorator(console)); return; }
        // The runner polls both seats for duo-capable games; keep the unused seat's buttons dark.
        var seat = seats[1];
        if (seat.Lights != (false, false, false, false) || step - seat.LightsAt >= 30)
        {
            console.LightButtons(false, false, false, false);
            seat.Lights = (false, false, false, false);
            seat.LightsAt = step;
        }
    }

    private void Input(int p, IPlayerConsole console)
    {
        var seat = seats[p];
        var buttons = console.ReadButtons();
        var press = buttons & ~seat.Previous;
        var release = seat.Previous & ~buttons;
        seat.Previous = buttons;
        var stick = console.ReadJoystick();
        var dir = stick.IsUp() ? JoystickDirection.Up : stick.IsDown() ? JoystickDirection.Down :
            stick.IsLeft() ? JoystickDirection.Left : stick.IsRight() ? JoystickDirection.Right : JoystickDirection.None;
        var fresh = dir != JoystickDirection.None && dir != seat.Direction;

        switch (Phase)
        {
            case LabPhase.Briefing:
                if (fresh && dir == JoystickDirection.Left && labChoice > 1) { labChoice--; Sfx.Play(Sfx.Click); }
                if (fresh && dir == JoystickDirection.Right && labChoice < unlockedLab) { labChoice++; Sfx.Play(Sfx.Click); }
                if (press.IsGreenPushed()) Begin();
                break;
            case LabPhase.Play:
                if (step < introUntil && (press & (Buttons.Green | Buttons.Red | Buttons.Blue)) != 0)
                {
                    introUntil = step; // any button dismisses the chamber card
                    press = Buttons.None;
                    seat.BlueSince = -1;
                }
                if (dir != JoystickDirection.None && (fresh || step >= seat.RepeatAt))
                {
                    var c = seat.Cursor;
                    seat.Cursor = new Cell(
                        Math.Clamp(c.X + (dir == JoystickDirection.Right ? 1 : dir == JoystickDirection.Left ? -1 : 0), 0, LabLevel.Width - 1),
                        Math.Clamp(c.Y + (dir == JoystickDirection.Down ? 1 : dir == JoystickDirection.Up ? -1 : 0), 0, LabLevel.Height - 1));
                    seat.RepeatAt = step + (fresh ? 8 : 3);
                    seat.MovedAt = step;
                    if (seat.Cursor != c) Sfx.Play(Sfx.Tick, .35f);
                }
                if (press.IsBluePushed()) { seat.BlueSince = step; seat.BlueUsed = false; }
                if (buttons.IsBluePushed() && seat.BlueSince >= 0 && !seat.BlueUsed && step - seat.BlueSince >= HoldSteps)
                {
                    seat.BlueUsed = true;
                    Hint(seat);
                }
                if (release.IsBluePushed() && seat.BlueSince >= 0)
                {
                    if (!seat.BlueUsed) NextSlot(seat, true);
                    seat.BlueSince = -1;
                }
                if (press.IsGreenPushed()) Green(seat);
                else if (press.IsRedPushed()) Lift(seat, seat.Cursor.Index);
                break;
            case LabPhase.Powered:
                if (PhaseSteps >= 30 && press.IsGreenPushed()) Advance();
                break;
        }
        seat.Direction = dir;

        var here = Phase == LabPhase.Play ? bench[seat.Cursor.Index] : Piece.Empty;
        var lights = Phase switch
        {
            LabPhase.Briefing => (false, true, false, p == 0),
            LabPhase.Play => (here is { IsPart: true, Fixed: false }, CanGreen(seat), true, p == 0),
            LabPhase.Powered => (false, PhaseSteps >= 30, false, p == 0),
            _ => (false, false, false, p == 0)
        };
        if (seat.Lights != lights || step - seat.LightsAt >= 30)
        {
            console.LightButtons(lights.Item1, lights.Item2, lights.Item3, lights.Item4);
            seat.Lights = lights;
            seat.LightsAt = step;
        }
    }

    private bool CanGreen(Seat seat)
    {
        var here = bench[seat.Cursor.Index];
        if (here.Kind == Kind.Empty) return slots.Length > 0 && tray[(int)slots[seat.Slot]] > 0;
        if (here.Fixed) return false;
        return here.Turnable || OtherFilter(here) != null;
    }

    private void NextSlot(Seat seat, bool sound)
    {
        if (slots.Length == 0) return;
        for (var k = 1; k <= slots.Length; k++)
        {
            var s = (seat.Slot + k) % slots.Length;
            if (tray[(int)slots[s]] == 0 && k < slots.Length) continue;
            seat.Slot = s;
            break;
        }
        if (sound) Sfx.Play(Sfx.Click, .6f);
    }

    /// <summary>One action on a cell per step: two players hitting the same optic together is one click.</summary>
    private bool Claim(int cell)
    {
        if (lastActionStep == step && lastActionCell == cell) return false;
        lastActionStep = step; lastActionCell = cell;
        return true;
    }

    private void Green(Seat seat)
    {
        var cell = seat.Cursor.Index;
        var here = bench[cell];
        if (here.Kind == Kind.Empty)
        {
            if (slots.Length == 0 || tray[(int)slots[seat.Slot]] == 0) { Sfx.Play(Sfx.Error, .5f); return; }
            if (!Claim(cell)) return;
            var part = slots[seat.Slot];
            Put(cell, Piece.Of(part, seat.Back));
            Sfx.Play(PlaceSound, .8f);
            if (tray[(int)part] == 0) NextSlot(seat, false);
            return;
        }
        if (here.Fixed) { Sfx.Play(Sfx.Error, .5f); return; }
        if (!Claim(cell)) return;
        if (here.Turnable)
        {
            seat.Back = !here.Back;
            Change(cell, here with { Back = !here.Back });
            Sfx.Play(TurnSound, .8f, here.Back ? 1.1f : .85f);
        }
        else if (OtherFilter(here) is Part swap)
        {
            tray[(int)here.AsPart!.Value]++;
            tray[(int)swap]--;
            Change(cell, Piece.Of(swap));
            Sfx.Play(TurnSound, .8f);
        }
        else Sfx.Play(Sfx.Error, .5f);
    }

    /// <summary>Green on a placed filter swaps it for the next filter colour left in the tray.</summary>
    private Part? OtherFilter(Piece here)
    {
        if (here.Kind != Kind.Filter || here.Fixed) return null;
        var mine = (int)here.AsPart!.Value;
        for (var k = 1; k < 3; k++)
        {
            var other = (Part)(2 + (mine - 2 + k) % 3);
            if (tray[(int)other] > 0) return other;
        }
        return null;
    }

    private void Put(int cell, Piece piece)
    {
        tray[(int)piece.AsPart!.Value]--;
        Change(cell, piece);
        var (x, y) = Centre(Cell.At(cell));
        rings.Add(new Ring(x, y, .7f, 6) { Color = Color.FromArgb(120, 150, 170), AltColor = Color.FromArgb(40, 60, 70) });
    }

    private void Lift(Seat seat, int cell)
    {
        var here = bench[cell];
        if (!here.IsPart || here.Fixed) { Sfx.Play(Sfx.Error, .45f); return; }
        if (!Claim(cell)) return;
        var part = here.AsPart!.Value;
        tray[(int)part]++;
        var slot = Array.IndexOf(slots, part);
        if (slot >= 0) seat.Slot = slot;
        if (here.Turnable) seat.Back = here.Back;
        Change(cell, Piece.Empty);
        Sfx.Play(LiftSound, .7f);
    }

    private void Change(int cell, Piece piece)
    {
        bench[cell] = piece;
        actions++;
        changedAt = step; changedCell = cell;
        Retrace();
    }

    private void Retrace()
    {
        var old = trace;
        previousRays = old.Rays;
        trace = Optics.Trace(Level, bench);
        foreach (var t in Level.Targets)
        {
            if (!trace.Satisfied(Level, t) || old.Satisfied(Level, t)) continue;
            Burst(Cell.At(t), MixColor(Level.Fixture(t).Bands), 14, 8);
            Sfx.Play(LockSound, .7f);
        }
        if (trace.TrippedSensors.Any(s => !old.TrippedSensors.Contains(s)))
        {
            alarmAt = step;
            Sfx.Play(AlarmSound, .6f);
        }
        litSince = trace.Solved ? step : -1;
    }

    // ---------- Hints ----------

    /// <summary>One step towards a solution, for <see cref="HintCost"/>: first the cheapest finish that keeps every
    /// part already placed (a short solver run), otherwise the stored solution, fixing a wrong part before adding one.</summary>
    private void Hint(Seat seat)
    {
        if (Phase != LabPhase.Play || trace.Solved) return;
        var mine = Enumerable.Range(0, LabLevel.Cells).Where(i => bench[i] is { IsPart: true, Fixed: false }).ToList();
        int cell; Piece? want;
        var keep = Solver.Solve(Level, bench, tray, HintNodes, 16);
        var finish = keep.Found.OrderBy(f => f.Count).FirstOrDefault();
        if (finish is { Count: > 0 })
        {
            cell = finish[0].Cell; want = finish[0].Piece;
        }
        else
        {
            var stored = Level.Solution.ToDictionary(p => p.Cell, p => p.Piece);
            var wrong = mine.FirstOrDefault(i => !stored.TryGetValue(i, out var s) || s != bench[i] with { Fixed = false }, -1);
            if (wrong >= 0)
            {
                cell = wrong;
                want = stored.TryGetValue(wrong, out var s) && s.Kind == bench[wrong].Kind ? s : null;
            }
            else
            {
                var missing = Level.Solution.First(p => bench[p.Cell].Kind == Kind.Empty);
                cell = missing.Cell; want = missing.Piece;
            }
        }
        if (!Claim(cell)) return;
        lastActionStep = -1;
        hints++;
        seat.Cursor = Cell.At(cell);
        hintAt = step; hintCell = cell;
        var here = bench[cell];
        if (want is not Piece w) { tray[(int)here.AsPart!.Value]++; Change(cell, Piece.Empty); }
        else if (here.Kind == Kind.Empty) Put(cell, w);
        else if (here.Kind == w.Kind && here.Turnable) Change(cell, w);
        else { tray[(int)here.AsPart!.Value]++; bench[cell] = Piece.Empty; Put(cell, w); }
        var slot = want is Piece wp ? Array.IndexOf(slots, wp.AsPart!.Value) : -1;
        if (slot >= 0 && tray[(int)slots[slot]] > 0) seat.Slot = slot;
        else if (slots.Length > 0 && tray[(int)slots[seat.Slot]] == 0) NextSlot(seat, false);
        Burst(Cell.At(cell), Color.FromArgb(255, 200, 90), 10, 6);
        Sfx.Play(HintSound, .8f);
    }

    // ---------- Flow ----------

    private void Burst(Cell c, Color color, int count, int radius)
    {
        var (x, y) = Centre(c);
        rings.Add(new Ring(x, y, .55f, radius) { Color = color, AltColor = ColorFx.Dim(color, .35f) });
        for (var i = 0; i < count; i++)
        {
            var a = i * MathF.Tau / count + step * .37f;
            var speed = .3f + (i % 4) * .14f;
            particles.Add(x, y, MathF.Cos(a) * speed, MathF.Sin(a) * speed, i % 5 == 0 ? Color.White : color, 12 + i % 9);
        }
    }

    /// <summary>Points for a chamber: 1000, plus 100 for every tray part left unused, less the hints, less 10 for
    /// every action past a generous allowance (three per part of the shortest solution, plus six).</summary>
    public static int Award(int partsLeft, int hints, int actions, int minParts) =>
        Math.Max(50, 1000 + 100 * partsLeft - HintCost * hints - 10 * Math.Max(0, actions - (3 * minParts + 6)));

    public void Update()
    {
        step++;
        particles.Update(); sweep.Update();
        foreach (var r in rings) r.Update();
        rings.RemoveAll(r => !r.Active);
        if (Phase == LabPhase.Play && litSince >= 0 && step - litSince >= SettleSteps)
        {
            lastAward = Award(tray.Sum(), hints, actions, Level.Solution.Count);
            score += lastAward;
            Enter(LabPhase.Powered);
            sweep.Start(6, 56, 34, 5);
            foreach (var t in Level.Targets) Burst(Cell.At(t), MixColor(Level.Fixture(t).Bands), 20, 14);
            Sfx.Play(Sfx.LevelUp);
            var lab = LabCampaign.LabOf(levelIndex);
            if (levelIndex == LabCampaign.LastOf(lab) && lab < LabCampaign.Labs.Count) SaveUnlocked(lab + 1);
        }
        else if (Phase == LabPhase.Powered && PhaseSteps >= PoweredSteps) Advance();
        else if (Phase == LabPhase.Finished && PhaseSteps >= FinishSteps)
            State = coop ? GameOverState.TeamWins : GameOverState.ScoreComplete;
        PlayMusic();
    }

    /// <summary>The lab's tune, kept low; silent for the finish.</summary>
    private void PlayMusic()
    {
        if (Phase == LabPhase.Finished) return;
        music.Play(LaserLabMusic.For(LabCampaign.LabOf(levelIndex)), 0, Phase == LabPhase.Briefing ? 0.35f : 0.5f);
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
