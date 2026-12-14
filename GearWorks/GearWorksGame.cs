using System.Drawing;
using Core;
using Core.Effects;
using Core.Inputs;
using Core.Scores;
using Core.Sounds;

namespace GearWorks;

public enum WorkshopPhase { Briefing, Build, Running, Complete }

/// <summary>A placement puzzle on a pegboard bench. The stick moves between pegs; Green fits the
/// selected part on an empty peg (or swaps the part on a full one for the next that fits); Red takes
/// a part off (or, on an empty peg, undoes); a Blue tap picks the next part in the tray and holding
/// Blue asks for a hint at a score cost. In CO-OP both seats share the bench and the tray; P2's
/// stick is inverted for the far side of the table. Yellow is the runner's pause.</summary>
public sealed partial class GearWorksGame : IDuoPlayableGameElement, IOwnButtonLights, IHighScoreGame
{
    public const int StepsPerSecond = 30;
    public const int HoldSteps = 14, HintHoldSteps = 15, CardSteps = 40, ClearSteps = 130, CompleteSteps = 150;
    private const int BannerSteps = 66;
    private readonly bool coop;
    private readonly Seat[] seats = { new(), new() };
    private readonly Stack<(int Hole, byte Before)> history = new();
    private readonly Particles sparks = new(.04f, 160);
    private readonly List<Ring> rings = new();
    private readonly Sweep sweep = new();
    private int levelIndex, step, phaseAt, litSince = -1, moves, hints, levelHints, score, award, startHall, picked;
    private int editAt = -100, editHole = -1, hintAt = -100, hintHole = -1, lastActionStep = -1, lastActionHole = -1;
    private int messageAt = -100, blockedAt = -100, blockedNode = -1;
    private string message = "";
    private Color messageColor;
    private byte[] pieces = Array.Empty<byte>();
    private int focusedSeat;
    private float spin = 1;
    private bool bannerDone;
    private TransmissionResult result = null!;
    private float[] angles = Array.Empty<float>();

    private static readonly Sound Clunk = Sound.Tone(Wave.Triangle, 430, 150, .075, .28f, .003, 2)
        .With(Sound.Noise(.04, 6300, 1900, .09f)).Named("gear works fit");
    private static readonly Sound Unfit = Sound.Tone(Wave.Triangle, 260, 520, .06, .2f, .003, 2)
        .With(Sound.Noise(.03, 3000, 6000, .06f)).Named("gear works lift");
    private static readonly Sound Grind = Sound.Noise(.19, 3500, 400, .15f)
        .With(Sound.Tone(Wave.Saw, 105, 80, .12, .14f)).Named("gear works jam");
    private static readonly Sound Bell = Sound.Tone(Wave.Sine, 1568, 1560, .5, .2f, .002, 3)
        .With(Sound.Tone(Wave.Sine, 2350, 2340, .35, .09f, .002, 4)).Named("gear works bell");
    private static readonly Sound MotorStart = Sound.Tone(Wave.Triangle, 95, 250, .22, .18f, .006, .8)
        .With(Sound.Notes("C5:0.5 E5 G5", .07, Wave.Pulse25, .11f, .8)).Named("gear works start");
    private static readonly Sound RunUp = Sound.Tone(Wave.Saw, 70, 330, .9, .12f, .02, .7)
        .With(Sound.Notes("C5 E5 G5 C6:2", .09, Wave.Pulse25, .12f, .8), .35).Named("gear works run-up");

    public static readonly string[] HallNames = { "APPRENTICE", "CLOCKROOM", "GEARBOX HALL", "FOUNDRY" };

    private sealed class Seat
    {
        public int Cursor, Option;
        public Buttons Previous = Buttons.Green | Buttons.Red | Buttons.Blue;
        public JoystickDirection Direction;
        public int RepeatAt, BlueAt = -1;
        public bool BlueFired;
        public (bool Red, bool Green, bool Blue, bool Yellow)? Lights;
        public int LightsAt = -100;
    }

    public GearWorksGame(bool coop = false)
    {
        this.coop = coop; Load(0); Enter(WorkshopPhase.Briefing);
    }

    public GearLevel Level => Workshop.Levels[levelIndex];
    public int LevelIndex => levelIndex;
    public WorkshopPhase Phase { get; private set; }
    public byte[] Pieces => pieces;
    public TransmissionResult Result => result;
    public int Cursor(int player) => seats[player - 1].Cursor;
    public Piece Selected(int player) => Level.Options.Count == 0 ? Piece.None : Level.Options[seats[player - 1].Option];
    public int PickedHall => picked;
    public int Moves => moves;
    public int Hints => hints;
    public int Score => score;
    public int LastAward => award;
    public int PartsPlaced => pieces.Count(c => c != 0);
    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => coop ? "gear-works-coop" : "gear-works-1p";
    public string HighScoreTitle => "GEAR WORKS";
    public int FinalScore => score;
    public float Angle(int node) => angles[node];
    private int PhaseSteps => step - phaseAt;
    public static int FirstOfHall(int hall) => Workshop.Levels.TakeWhile(l => l.Hall < hall).Count();
    public static int HallCount => Workshop.Levels.Max(l => l.Hall) + 1;

    /// <summary>A workshop's full value: later halls are worth more.</summary>
    public static int BaseAward(GearLevel l) => 400 + 200 * l.Hall;

    private void Load(int index)
    {
        levelIndex = index;
        pieces = new byte[Level.Holes.Count];
        focusedSeat = 0;
        result = Transmission.Trace(Level, pieces);
        angles = Enumerable.Range(0, Level.NodeCount).Select(i => i * .19f).ToArray();
        SynchronizeAngles();
        levelHints = 0; history.Clear();
        // Start the cursors on the pegs nearest each seat's end of the bench.
        seats[0].Cursor = Enumerable.Range(0, Level.Holes.Count).OrderBy(h => -Level.Holes[h].Y * 64 + Level.Holes[h].X).First();
        seats[1].Cursor = Enumerable.Range(0, Level.Holes.Count).OrderBy(h => Level.Holes[h].Y * 64 - Level.Holes[h].X).First();
        seats[0].Option = seats[1].Option = 0;
        editAt = hintAt = messageAt = blockedAt = -100; editHole = hintHole = blockedNode = -1;
        lastActionStep = lastActionHole = -1;
        litSince = -1; sparks.Clear(); rings.Clear(); spin = 1; bannerDone = false;
        sweep.Start(8, 55, 24, 4);
    }

    private void Enter(WorkshopPhase p) { Phase = p; phaseAt = step; }

    public void HandleInput(IPlayerConsole console) => Input(0, console);
    public void Handle2PInput(IPlayerConsole console)
    {
        if (coop) Input(1, new PlayerConsoleInversionDecorator(console));
        else Lights(seats[1], console, (false, false, false, false));
    }

    private void Lights(Seat seat, IPlayerConsole console, (bool Red, bool Green, bool Blue, bool Yellow) lights)
    {
        if (seat.Lights != lights || step - seat.LightsAt >= 30)
        { console.LightButtons(lights.Red, lights.Green, lights.Blue, lights.Yellow); seat.Lights = lights; seat.LightsAt = step; }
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
        bool repeat = dir != JoystickDirection.None && (dir != seat.Direction || step >= seat.RepeatAt);
        if (repeat) seat.RepeatAt = step + (dir == seat.Direction ? 5 : 10);
        if (Phase == WorkshopPhase.Briefing)
        {
            if (repeat && (dir == JoystickDirection.Left || dir == JoystickDirection.Right))
            {
                picked = (picked + (dir == JoystickDirection.Right ? 1 : HallCount - 1)) % HallCount;
                Sfx.Play(Sfx.Tick, .5f);
            }
            if (press.IsGreenPushed())
            {
                startHall = picked;
                Load(FirstOfHall(picked)); Enter(WorkshopPhase.Build); Sfx.Play(Sfx.Select);
            }
        }
        else if (Phase == WorkshopPhase.Build)
        {
            if (repeat)
            {
                int dx = dir == JoystickDirection.Left ? -1 : dir == JoystickDirection.Right ? 1 : 0;
                int dy = dir == JoystickDirection.Up ? -1 : dir == JoystickDirection.Down ? 1 : 0;
                int next = Level.Neighbor(seat.Cursor, dx, dy);
                if (next != seat.Cursor) { focusedSeat = p; Sfx.Play(Sfx.Tick, .45f); }
                seat.Cursor = next;
            }
            if (press != Buttons.None && (press & ~Buttons.Yellow) != Buttons.None) { focusedSeat = p; bannerDone = true; }
            if (dir != JoystickDirection.None) bannerDone = true;
            if (press.IsBluePushed()) { seat.BlueAt = step; seat.BlueFired = false; }
            if (buttons.IsBluePushed() && seat.BlueAt >= 0 && !seat.BlueFired && step - seat.BlueAt >= HintHoldSteps)
            {
                seat.BlueFired = true; Hint(seat);
            }
            if (release.IsBluePushed())
            {
                if (seat.BlueAt >= 0 && !seat.BlueFired) NextOption(seat);
                seat.BlueAt = -1;
            }
            if (press.IsRedPushed())
            {
                if (pieces[seat.Cursor] != 0) Set(seat.Cursor, 0, false);
                else Undo();
            }
            else if (press.IsGreenPushed()) Fit(seat);
        }
        else if (Phase == WorkshopPhase.Running && PhaseSteps >= CardSteps && press.IsGreenPushed()) Advance();
        seat.Direction = dir;
        bool build = Phase == WorkshopPhase.Build;
        Lights(seat, console, (build && (pieces[seat.Cursor] != 0 || history.Count > 0),
            Phase == WorkshopPhase.Briefing || (build && CanFit(seat)) || (Phase == WorkshopPhase.Running && PhaseSteps >= CardSteps),
            build, p == 0));
    }

    private bool CanFit(Seat seat)
    {
        if (pieces[seat.Cursor] != 0) return true;
        var left = Level.Remaining(pieces);
        return Level.Options.Any(o => left[o.Kind] > 0);
    }

    /// <summary>Blue tap: the next part in the tray that's still in stock.</summary>
    private void NextOption(Seat seat)
    {
        var left = Level.Remaining(pieces);
        int n = Level.Options.Count;
        for (int k = 1; k <= n; k++)
        {
            int o = (seat.Option + k) % n;
            if (left[Level.Options[o].Kind] > 0 || k == n) { seat.Option = o; break; }
        }
        Sfx.Play(Sfx.Click, .5f, .9f + seat.Option * .06f);
    }

    private void Fit(Seat seat)
    {
        int h = seat.Cursor;
        var left = Level.Remaining(pieces);
        int n = Level.Options.Count;
        if (pieces[h] == 0)
        {
            // An exhausted selection rolls on to the next part in stock.
            int o = seat.Option;
            for (int k = 0; k < n && left[Level.Options[o].Kind] <= 0; k++) o = (o + 1) % n;
            if (left[Level.Options[o].Kind] <= 0) { Say("TRAY EMPTY", Danger); Sfx.Play(Sfx.Error, .5f); return; }
            seat.Option = o;
            var piece = Level.Options[o];
            int blocker = Level.Blocker(pieces, h, piece);
            if (blocker != -1) { Blocked(h, blocker); return; }
            Set(h, piece.Code, false);
            return;
        }
        // On a full peg, Green swaps in the next part (or face) that's in stock and fits.
        var current = Piece.FromCode(pieces[h]);
        left[current.Kind]++;
        int at = Math.Max(0, IndexOf(current));
        var without = (byte[])pieces.Clone(); without[h] = 0;
        int firstBlocker = int.MinValue;
        for (int k = 1; k < n; k++)
        {
            var candidate = Level.Options[(at + k) % n];
            if (left[candidate.Kind] <= 0) continue;
            int blocker = Level.Blocker(without, h, candidate);
            if (blocker != -1) { if (firstBlocker == int.MinValue) firstBlocker = blocker; continue; }
            seat.Option = (at + k) % n;
            Set(h, candidate.Code, false);
            return;
        }
        if (firstBlocker != int.MinValue) Blocked(h, firstBlocker);
        else { Say("NO OTHER PART", Danger); Sfx.Play(Sfx.Error, .5f); }
    }

    private int IndexOf(Piece p)
    {
        for (int i = 0; i < Level.Options.Count; i++) if (Level.Options[i] == p) return i;
        return -1;
    }

    private void Blocked(int hole, int blocker)
    {
        blockedAt = step; blockedNode = blocker;
        Say(blocker >= 0 ? "GEARS CLASH" : blocker == -2 - Level.Obstacles.Count ? "OFF THE BENCH" : "BOLTED IN THE WAY", Danger);
        Sfx.Play(Sfx.Error, .55f);
        var (hx, hy) = Level.Holes[hole];
        float bx, by;
        if (blocker >= 0) { bx = Level.X[blocker]; by = Level.Y[blocker]; }
        else if (-2 - blocker < Level.Obstacles.Count) { var o = Level.Obstacles[-2 - blocker]; bx = o.Bolt ? o.X : o.X + o.W / 2f; by = o.Bolt ? o.Y : o.Y + o.H / 2f; }
        else { bx = hx; by = hy; }
        SparksAt((hx + bx) / 2, (hy + by) / 2, 9);
    }

    private void Say(string text, Color color) { message = text; messageColor = color; messageAt = step; }

    private void Set(int h, byte code, bool hint)
    {
        // Two seats pressing on one peg in the same step apply once.
        if (lastActionStep == step && lastActionHole == h) return;
        if (pieces[h] == code) return;
        lastActionStep = step; lastActionHole = h;
        history.Push((h, pieces[h]));
        bool removing = code == 0;
        pieces[h] = code;
        moves++;
        if (hint) { hints++; levelHints++; hintAt = step; hintHole = h; Say($"HINT -{HintPercent}%", Teal); }
        editAt = step; editHole = h;
        var (x, y) = Level.Holes[h];
        if (removing) Sfx.Play(Unfit, .7f);
        else
        {
            Burst(x, y, hint ? Teal : Brass, 8, 5);
            Sfx.Play(Clunk, .75f, .84f + Piece.FromCode(code).Front * .15f);
        }
        Retrace();
    }

    private void Undo()
    {
        if (!history.TryPop(out var last)) { Sfx.Play(Sfx.Error, .4f); return; }
        pieces[last.Hole] = last.Before;
        editAt = step; editHole = last.Hole;
        Sfx.Play(Sfx.Back, .55f); Retrace();
    }

    public const int HintPercent = 30;

    private void Hint(Seat seat)
    {
        var hint = Solver.Hint(Level, pieces);
        if (hint is not var (h, piece)) return;
        seat.Cursor = h;
        int o = IndexOf(piece);
        if (o >= 0) seat.Option = o;
        // Undo history stays: an undone hint isn't refunded.
        lastActionStep = -1;
        Set(h, piece.Code, true);
    }

    private void Retrace()
    {
        var old = result;
        result = Transmission.Trace(Level, pieces);
        if (!result.Locked)
        {
            SynchronizeAngles();
            if (old.Locked) Sfx.Play(MotorStart, .6f);
            foreach (int i in result.RunningMachines)
                if (!old.RunningMachines.Contains(i))
                { Burst(Level.X[i], Level.Y[i], Teal, 19, 10); Sfx.Play(MotorStart, .75f); }
        }
        else if (!old.Locked || !result.Locks.SequenceEqual(old.Locks))
        { Sfx.Play(Grind, .8f); var (x, y) = Contact(result.Locks[0]); SparksAt(x, y, 15); Say("LOCKED!", Danger); }
        foreach (int i in Level.Machines)
        {
            if (result.Locked || result.Speeds[i] is not Ratio now || now == Level.Fixtures[i].Speed) continue;
            if (!old.Locked && old.Speeds[i] == now) continue;
            var want = Level.Fixtures[i].Speed;
            Say(now.N * want.N < 0 ? "WRONG WAY" : Math.Abs(now.Value) > Math.Abs(want.Value) ? "TOO FAST" : "TOO SLOW", Copper);
        }
        foreach (int b in result.RingingBells)
            if (!old.RingingBells.Contains(b)) { Sfx.Play(Bell, .8f); Say("BELL RINGS!", Danger); }
        litSince = result.Solved ? step : -1;
    }

    private void SynchronizeAngles()
    {
        // Align the teeth at each contact. The kinematics are solved exactly in Transmission,
        // independently of these visual phases.
        var visited = new bool[Level.NodeCount];
        var q = new Queue<int>();
        foreach (int m in Level.Motors) { q.Enqueue(m); visited[m] = true; }
        while (q.TryDequeue(out int a))
        foreach (var m in result.Meshes)
        {
            if (m.A != a && m.B != a) continue;
            bool f = m.A == a; int b = f ? m.B : m.A;
            if (visited[b]) continue;
            int ta = 2 * (f ? m.RadiusA : m.RadiusB), tb = 2 * (f ? m.RadiusB : m.RadiusA);
            float theta = MathF.Atan2(Level.Y[b] - Level.Y[a], Level.X[b] - Level.X[a]);
            float deckPhase = m.Deck == Deck.Rear ? .18f : 0;
            float target = theta + MathF.PI - (MathF.PI - ta * (theta - angles[a] - deckPhase)) / tb - deckPhase;
            angles[b] += MathF.IEEERemainder(target - angles[b], MathF.Tau / tb);
            visited[b] = true; q.Enqueue(b);
        }
    }

    public void Update()
    {
        step++; sparks.Update(); sweep.Update();
        foreach (var r in rings) r.Update();
        rings.RemoveAll(r => !r.Active);
        if (Phase == WorkshopPhase.Running)
        {
            // The run-up: the motor winds up to four times speed once the workshop is proven.
            float t = Math.Min(1, PhaseSteps / 50f);
            spin = 1 + 3 * t * t * (3 - 2 * t);
        }
        if (!result.Locked)
        {
            for (int i = 0; i < angles.Length; i++)
            {
                float v = result.Speeds[i]?.Value ?? 0;
                angles[i] = MathF.IEEERemainder(angles[i] + v * .073f * spin, MathF.Tau);
            }
        }
        else if (Phase == WorkshopPhase.Build && step % 8 == 0)
            foreach (var l in result.Locks.Take(2)) { var (x, y) = Contact(l); SparksAt(x, y, 3); }
        if (Phase == WorkshopPhase.Build && step % 20 == 0 && result.RingingBells.Count > 0) Sfx.Play(Bell, .35f);

        if (Phase == WorkshopPhase.Build && litSince >= 0 && step - litSince >= HoldSteps)
        {
            int extra = Math.Max(0, PartsPlaced - Level.Par);
            int percent = Math.Max(15, 100 - 20 * extra - HintPercent * levelHints);
            award = BaseAward(Level) * percent / 100;
            score += award;
            Enter(WorkshopPhase.Running); sweep.Start(8, 56, 38);
            foreach (int i in result.RunningMachines) Burst(Level.X[i], Level.Y[i], Teal, 23, 14);
            Sfx.Play(RunUp, .8f);
        }
        else if (Phase == WorkshopPhase.Running)
        {
            if (PhaseSteps % 9 == 0)
                foreach (int i in result.RunningMachines) MachineSpray(i);
            if (PhaseSteps == CardSteps) Sfx.Play(Sfx.LevelUp);
            if (PhaseSteps >= ClearSteps) Advance();
        }
        else if (Phase == WorkshopPhase.Complete)
        {
            fireworks.Update(); fireworks.Update();
            if (PhaseSteps % 25 == 1)
                fireworks.Burst((PhaseSteps / 25) % 2 == 0 ? FireworkShell.Peony : FireworkShell.Chrysanthemum,
                    10 + (PhaseSteps * 17) % 44, 11 + (PhaseSteps * 7) % 6, (PhaseSteps / 25) % 2 == 0 ? Brass : Teal, Teal, .42f);
            if (PhaseSteps >= CompleteSteps) State = coop ? GameOverState.TeamWins : GameOverState.ScoreComplete;
        }
    }

    private void Advance()
    {
        if (levelIndex == Workshop.Levels.Count - 1)
        { Enter(WorkshopPhase.Complete); Sfx.Play(Sfx.BigClear); return; }
        Load(levelIndex + 1); Enter(WorkshopPhase.Build);
    }

    private void Burst(float x, float y, Color color, int count, int radius)
    {
        rings.Add(new Ring(x, y, .55f, radius) { Color = color, AltColor = ColorFx.Dim(color, .4f) });
        for (int i = 0; i < count; i++)
        {
            float a = i * MathF.Tau / count + step * .1f, v = .3f + (i % 5) * .16f;
            sparks.Add(x, y, MathF.Cos(a) * v, MathF.Sin(a) * v - .1f, i % 4 == 0 ? Color.White : color, 12 + i % 12);
        }
    }

    private void MachineSpray(int i)
    {
        var f = Level.Fixtures[i];
        float x = f.X, y = f.Y;
        for (int k = 0; k < 4; k++)
        {
            float a = step * .37f + k * 1.57f;
            Color c = f.Style switch { Machine.Dynamo => Color.FromArgb(140, 220, 255), Machine.Piston => Color.FromArgb(220, 230, 235), _ => Teal };
            sparks.Add(x + MathF.Cos(a) * 3, y + MathF.Sin(a) * 3, MathF.Cos(a) * .5f, MathF.Sin(a) * .5f - .25f, c, 10 + k * 3);
        }
    }

    private (float X, float Y) Contact(MeshContact m)
    {
        float f = m.RadiusA / (float)Math.Max(1, m.RadiusA + m.RadiusB);
        return (Level.X[m.A] + (Level.X[m.B] - Level.X[m.A]) * f, Level.Y[m.A] + (Level.Y[m.B] - Level.Y[m.A]) * f);
    }

    private void SparksAt(float x, float y, int count)
    {
        for (int i = 0; i < count; i++)
        {
            float a = (step + i * 2.399f) * .91f;
            sparks.Add(x, y, MathF.Cos(a) * .85f, MathF.Sin(a) * .9f - .3f,
                i % 3 == 0 ? Color.White : Color.FromArgb(255, 96 + i % 4 * 28, 25), 11 + i % 8);
        }
    }
}
