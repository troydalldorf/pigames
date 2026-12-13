using System.Drawing;
using Core;
using Core.Effects;
using Core.Inputs;
using Core.Scores;
using Core.Sounds;

namespace GearWorks;

public enum WorkshopPhase { Briefing, Build, Running, Complete }

/// <summary>One shared mechanical bench. Green cycles the selected gear; Red undoes the last
/// operation, Blue applies one helpful change (at score cost). Both players can edit the same
/// machine, with inverted P2 stick for the opposite end of the cabinet. Yellow is runner pause.</summary>
public sealed partial class GearWorksGame : IDuoPlayableGameElement, IOwnButtonLights, IHighScoreGame
{
    public const int StepsPerSecond = 30;
    private const int HoldSteps = 17, ClearSteps = 85, CompleteSteps = 105;
    private readonly bool coop;
    private readonly Seat[] seats = { new(), new() };
    private readonly Stack<uint> history = new();
    private readonly Particles sparks = new(.04f, 110);
    private readonly List<Ring> rings = new();
    private readonly Sweep sweep = new();
    private int levelIndex, step, phaseAt, litSince = -1, moves, hints, score, par, award;
    private int editAt = -100, editIndex = -1, hintAt = -100, hintIndex = -1, lastActionStep = -1, lastActionMount = -1;
    private uint state;
    private int focusedSeat;
    private float viewScale=1, viewCx=32, viewCy=32;
    private TransmissionResult result = null!;
    private float[] angles = Array.Empty<float>();
    private static readonly Sound Clunk = Sound.Tone(Wave.Triangle, 430, 150, .075, .28f, .003, 2)
        .With(Sound.Noise(.04, 6300, 1900, .09f)).Named("gear works fit");
    private static readonly Sound Grind = Sound.Noise(.19, 3500, 400, .15f)
        .With(Sound.Tone(Wave.Saw, 105, 80, .12, .14f)).Named("gear works jam");
    private static readonly Sound MotorStart = Sound.Tone(Wave.Triangle, 95, 250, .22, .18f, .006, .8)
        .With(Sound.Notes("C5:0.5 E5 G5", .07, Wave.Pulse25, .11f, .8)).Named("gear works start");

    private sealed class Seat
    {
        public int Cursor;
        public Buttons Previous = Buttons.Green | Buttons.Red | Buttons.Blue;
        public JoystickDirection Direction;
        public int RepeatAt;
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
    public uint Arrangement => state;
    public TransmissionResult Result => result;
    public int Cursor(int player) => seats[player - 1].Cursor;
    public int Moves => moves;
    public int Hints => hints;
    public int Score => score;
    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => coop ? "gear-works-coop" : "gear-works-1p";
    public string HighScoreTitle => "GEAR WORKS";
    public int FinalScore => score;
    public float Angle(int i) => angles[i];
    private int PhaseSteps => step - phaseAt;

    private void Load(int index)
    {
        levelIndex = index; state = Level.InitialState;
        ConfigureView(); focusedSeat=0;
        result = Transmission.Trace(Level, state);
        angles = Enumerable.Range(0, Level.Mounts.Count).Select(i => i * .19f).ToArray();
        SynchronizeAngles();
        moves = hints = 0; history.Clear();
        var solution = Transmission.NearestSolution(Level, state) ?? Level.SolutionState;
        // The green button cycles through the wheels on a mount; count actual required presses,
        // rather than counting a size change as a single press.
        par = 0;
        foreach (int i in Level.Editable)
        {
            var w = Level.WheelAt(state, i);
            for (int j = 0; j < 4 && w != Level.WheelAt(solution, i); j++)
            { par++; w = Level.Mounts[i].Next(w); }
        }
        seats[0].Cursor = Level.Editable[0]; seats[1].Cursor = Level.Editable[^1];
        editAt = hintAt = -100; editIndex = hintIndex = -1;
        lastActionStep = lastActionMount = -1;
        litSince = -1; sparks.Clear(); rings.Clear();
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
        seat.Previous = buttons;
        var stick = console.ReadJoystick();
        var dir = stick.IsUp() ? JoystickDirection.Up : stick.IsDown() ? JoystickDirection.Down :
            stick.IsLeft() ? JoystickDirection.Left : stick.IsRight() ? JoystickDirection.Right : JoystickDirection.None;
        if (Phase == WorkshopPhase.Briefing)
        {
            if (press.IsGreenPushed()) { Enter(WorkshopPhase.Build); Sfx.Play(Sfx.Select); }
        }
        else if (Phase == WorkshopPhase.Build)
        {
            if (dir != JoystickDirection.None && (dir != seat.Direction || step >= seat.RepeatAt))
            {
                int dx = dir == JoystickDirection.Left ? -1 : dir == JoystickDirection.Right ? 1 : 0;
                int dy = dir == JoystickDirection.Up ? -1 : dir == JoystickDirection.Down ? 1 : 0;
                int next = Level.Neighbor(seat.Cursor, dx, dy);
                if (next != seat.Cursor) { focusedSeat=p; Sfx.Play(Sfx.Tick, .45f); }
                seat.Cursor = next;
                seat.RepeatAt = step + (dir == seat.Direction ? 5 : 10);
            }
            if (press.IsRedPushed() || press.IsGreenPushed() || press.IsBluePushed()) focusedSeat=p;
            if (press.IsRedPushed()) Undo();
            else if (press.IsBluePushed()) Hint(seat);
            else if (press.IsGreenPushed())
            {
                var mount = Level.Mounts[seat.Cursor];
                if (!mount.Editable) Sfx.Play(Sfx.Error, .5f);
                else Change(seat.Cursor, mount.Next(Level.WheelAt(state, seat.Cursor)), false);
            }
        }
        else if (Phase == WorkshopPhase.Running && PhaseSteps >= 36 && press.IsGreenPushed()) Advance();
        seat.Direction = dir;
        Lights(seat, console, (Phase == WorkshopPhase.Build && history.Count > 0,
            Phase == WorkshopPhase.Briefing || (Phase == WorkshopPhase.Build && Level.Mounts[seat.Cursor].Editable) ||
            (Phase == WorkshopPhase.Running && PhaseSteps >= 36),
            Phase == WorkshopPhase.Build, p == 0));
    }

    private void Change(int i, Wheel wheel, bool hint)
    {
        // Concurrent clicks on the same shaft apply once; distinct shafts share the bench.
        if (lastActionStep == step && lastActionMount == i) return;
        if (!Level.Mounts[i].Allows(wheel) || Level.WheelAt(state, i) == wheel) return;
        lastActionStep = step; lastActionMount = i;
        history.Push(state); state = GearLevel.WithWheel(state, i, wheel);
        moves++; if (hint) { hints++; hintAt = step; hintIndex = i; }
        editAt = step; editIndex = i;
        Burst(Level.Mounts[i], hint ? Teal : Brass, 8, 5);
        Sfx.Play(Clunk, .75f, .84f + (int)wheel * .15f);
        Retrace();
    }

    private void Undo()
    {
        if (!history.TryPop(out uint before)) { Sfx.Play(Sfx.Error, .4f); return; }
        editIndex = Level.Editable.First(i => Level.WheelAt(state, i) != Level.WheelAt(before, i));
        editAt = step;
        state = before;
        // Undo restores the arrangement, not the score cost of an experiment.
        Sfx.Play(Sfx.Back, .55f); Retrace();
    }

    private void Hint(Seat seat)
    {
        uint? solution = Transmission.NearestSolution(Level, state);
        if (solution is not uint best || best == state) return;
        int index = Level.Editable.First(i => Level.WheelAt(state, i) != Level.WheelAt(best, i));
        // If a nearest solution requires clearing a colliding gear, remove it before adding gears.
        var clearing = Level.Editable.Where(i => Level.WheelAt(state, i) != Level.WheelAt(best, i) &&
            (int)Level.WheelAt(best, i) < (int)Level.WheelAt(state, i)).ToArray();
        if (clearing.Length > 0) index = clearing[0];
        seat.Cursor = index;
        Change(index, Level.WheelAt(best, index), true);
    }

    private void Retrace()
    {
        var old = result;
        result = Transmission.Trace(Level, state);
        if (result.Jams.Count == 0)
        {
            SynchronizeAngles();
            if (old.Jams.Count > 0) Sfx.Play(MotorStart, .7f);
            foreach (int i in result.RunningOutputs)
                if (!old.RunningOutputs.Contains(i))
                { Burst(Level.Mounts[i], Teal, 19, 10); Sfx.Play(MotorStart, .75f); }
        }
        else if (old.Jams.Count == 0 || !result.Jams.SequenceEqual(old.Jams))
        { Sfx.Play(Grind, .8f); JamSparks(result.Jams[0], 15); }
        litSince = result.Solved ? step : -1;
    }

    private void SynchronizeAngles()
    {
        // Align the animated teeth at the contact points. The angular constraints are still
        // solved exactly in Transmission, independently of these visual phases.
        var visited = new bool[Level.Mounts.Count];
        var q = new Queue<int>(); q.Enqueue(Level.Motor); visited[Level.Motor] = true;
        while (q.TryDequeue(out int a))
        foreach (var m in result.Meshes)
        {
            if (m.A != a && m.B != a) continue;
            bool f = m.A == a; int b = f ? m.B : m.A;
            if (visited[b]) continue;
            int ta = 2 * (f ? m.RadiusA : m.RadiusB), tb = 2 * (f ? m.RadiusB : m.RadiusA);
            var from = Level.Mounts[a]; var to = Level.Mounts[b];
            float theta = MathF.Atan2(to.Y - from.Y, to.X - from.X);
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
        if (result.Jams.Count == 0)
        {
            for (int i = 0; i < angles.Length; i++)
            {
                float v = result.Speeds[i]?.Value ?? 0;
                angles[i] = MathF.IEEERemainder(angles[i] + v * .073f, MathF.Tau);
            }
        }
        else if (Phase == WorkshopPhase.Build && step % 8 == 0)
            foreach (var jam in result.Jams.Take(2)) JamSparks(jam, 3);

        if (Phase == WorkshopPhase.Build && litSince >= 0 && step - litSince >= HoldSteps)
        {
            award = Math.Max(100, 1000 - Math.Max(0, moves - par) * 35 - hints * 190);
            score += award;
            Enter(WorkshopPhase.Running); sweep.Start(8, 56, 38);
            foreach (int i in result.RunningOutputs) Burst(Level.Mounts[i], Teal, 23, 14);
            Sfx.Play(Sfx.LevelUp);
        }
        else if (Phase == WorkshopPhase.Running && PhaseSteps >= ClearSteps) Advance();
        else if (Phase == WorkshopPhase.Complete && PhaseSteps >= CompleteSteps)
            State = coop ? GameOverState.TeamWins : GameOverState.ScoreComplete;
    }

    private void Advance()
    {
        if (levelIndex == Workshop.Levels.Count - 1)
        { Enter(WorkshopPhase.Complete); Sfx.Play(Sfx.BigClear); return; }
        Load(levelIndex + 1); Enter(WorkshopPhase.Build);
    }

    private void Burst(Mount m, Color color, int count, int radius)
    {
        var (x,y)=Screen(m);
        rings.Add(new Ring(x, y, .55f, radius) { Color = color, AltColor = ColorFx.Dim(color, .4f) });
        for (int i = 0; i < count; i++)
        {
            float a = i * MathF.Tau / count + step * .1f, v = .3f + (i % 5) * .16f;
            sparks.Add(x, y, MathF.Cos(a) * v, MathF.Sin(a) * v - .1f,
                i % 4 == 0 ? Color.White : color, 12 + i % 12);
        }
    }

    private (float X, float Y) Contact(int a, int b, Deck deck)
    {
        var m = Level.Mounts[a]; var o = Level.Mounts[b];
        int ra = m.RadiusAt(state, a, deck), rb = o.RadiusAt(state, b, deck);
        float f = ra / (float)Math.Max(1, ra + rb);
        return ScreenPoint(m.X + (o.X - m.X) * f, m.Y + (o.Y - m.Y) * f);
    }

    private void ConfigureView()
    {
        // Zoom the small introductory mechanisms to use the entire panel. Compute this once
        // per workshop from the largest possible wheel at each mount, so edits don't shift the
        // camera. Keep the model coordinates/ratios completely independent of presentation.
        int MaxR(Mount m) => m.Editable ? Math.Max(2, Enum.GetValues<Wheel>().Where(m.Allows).Max(w=>(int)w*2)) :
            Math.Max((int)m.Initial*2,(int)m.Rear*2);
        float minX=Level.Mounts.Min(m=>m.X-MaxR(m)-2), maxX=Level.Mounts.Max(m=>m.X+MaxR(m)+2);
        float minY=Level.Mounts.Min(m=>m.Y-MaxR(m)-2), maxY=Level.Mounts.Max(m=>m.Y+MaxR(m)+2);
        viewScale=Math.Max(1,Math.Min(2,Math.Min(54/(maxX-minX),42/(maxY-minY))));
        if(viewScale>1.06f){viewCx=(minX+maxX)/2;viewCy=(minY+maxY)/2;}
        else {viewScale=1;viewCx=32;viewCy=32;}
    }
    private (float X,float Y) ScreenPoint(float x,float y) => (32+(x-viewCx)*viewScale,32+(y-viewCy)*viewScale);
    private (int X,int Y) Screen(Mount m)
    {
        var (x,y)=ScreenPoint(m.X,m.Y);
        return ((int)MathF.Round(x),(int)MathF.Round(y));
    }
    private int VisualRadius(int r) => (int)MathF.Round(r*viewScale);

    private void JamSparks(JamContact jam, int count)
    {
        var (x, y) = Contact(jam.A, jam.B, jam.Deck);
        for (int i = 0; i < count; i++)
        {
            float a = (step + i * 2.399f) * .91f;
            sparks.Add(x, y, MathF.Cos(a) * .85f, MathF.Sin(a) * .9f - .3f,
                i % 3 == 0 ? Color.White : Color.FromArgb(255, 96 + i % 4 * 28, 25), 11 + i % 8);
        }
    }
}
