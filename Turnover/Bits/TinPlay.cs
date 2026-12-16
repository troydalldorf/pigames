namespace Turnover.Bits;

public enum TinEventKind { Step, Push, Hop, Turn, Sweet, Cherry, Land, CubeLand, Squashed, Singed, Rewind, Cleared }

/// <summary>Something that just happened, for sounds and sparks. X and Y are the cell, in the tin as it stands now.</summary>
public readonly record struct TinEvent(TinEventKind Kind, int X, int Y);

public enum Beat { Rest, Walk, Rise, Drift, Turn, Fall, Dead, Done }

/// <summary>What one seat is asking for this step. Presses are true for one step; the stick is held.</summary>
public struct TinInput
{
    public int Stick;        // -1, 0, 1
    public bool Back;        // stick pulled down: rewind
    public bool Hop, Cw, Ccw;
}

/// <summary>
/// One tin being played in real time: turns presses into <see cref="TinRules"/> moves and plays them out a beat at
/// a time. A mishap (a squashed sweet, a singed baker) shows for a moment, then takes back just that move.
/// </summary>
public sealed class TinPlay
{
    public const double WalkMs = 95, PushMs = 140, RiseMs = 85, DriftMs = 75, TurnMs = 300, DeadMs = 650;
    private const double FirstFallMs = 62, FastFallMs = 26, RepeatAfterMs = 170, RewindAfterMs = 350, RewindEveryMs = 90;

    private readonly Stack<TinState> history = new();
    private readonly List<CubeMove> moved = new();
    private readonly HashSet<(int, int)> falling = new();
    private int hopDir, drifts, fell;
    private double beatMs, stickMs, backMs;
    private TinInput pending;
    private bool stepped;                  // the stick has had its first step since it was pushed

    public TinPlay(Room room)
    {
        Room = room;
        Now = TinSolver.Start(room.Rows);
        (FromX, FromY) = (Now.X, Now.Y);
    }

    public Room Room { get; }
    public TinState Now { get; private set; }
    public Beat Beat { get; private set; } = Beat.Rest;
    public double BeatAge { get; private set; }
    public int FromX { get; private set; }
    public int FromY { get; private set; }
    public int TurnDir { get; private set; }
    public int UndoDepth => history.Count;
    public int Drifts => drifts;
    public double RewindGlow { get; private set; }
    public IReadOnlyList<CubeMove> Moved => moved;
    public List<TinEvent> Events { get; } = new();

    /// <summary>How far through the current beat, 0 to 1.</summary>
    public float Progress => Beat is Beat.Rest or Beat.Done || beatMs <= 0 ? 1 : (float)Math.Min(1, BeatAge / beatMs);

    /// <summary>The tin's tilt on screen, in radians: it swings from a quarter turn back to level.</summary>
    public float Angle
    {
        get
        {
            if (Beat != Beat.Turn) return 0;
            var p = Progress;
            var e = p < .5f ? 2 * p * p : 1 - (2 - 2 * p) * (2 - 2 * p) / 2;
            return -TurnDir * (1 - e) * MathF.PI / 2;
        }
    }

    public void Step(double ms, TinInput input)
    {
        RewindGlow = Math.Max(0, RewindGlow - ms / 250);
        if (Beat == Beat.Done) return;
        stickMs = input.Stick != 0 ? stickMs + ms : 0;
        if (input.Stick == 0) stepped = false;
        if (!input.Back) backMs = 0;
        if (input.Hop || input.Cw || input.Ccw) pending = input;   // a press mid-move waits its turn
        if (Beat != Beat.Rest)
        {
            BeatAge += ms;
            if (BeatAge < beatMs) return;
            var over = BeatAge - beatMs;
            Next(input);
            if (Beat != Beat.Rest) { BeatAge = over; return; }
        }
        if (Beat == Beat.Rest) Choose(input, ms);
    }

    private void Choose(TinInput input, double ms)
    {
        var press = pending;
        pending = default;
        if (press.Cw || press.Ccw)
        {
            Remember();
            TurnDir = press.Cw ? 1 : -1;
            TinRules.Turn(Now, TurnDir);
            Begin(Beat.Turn, TurnMs, Now.X, Now.Y);
            Say(TinEventKind.Turn);
            return;
        }
        if (press.Hop)
        {
            var before = Now.Clone();
            if (Moving(() => TinRules.Rise(Now), Beat.Rise, RiseMs))
            {
                history.Push(before);
                hopDir = input.Stick != 0 ? input.Stick : press.Stick;
                drifts = 0;
                Say(TinEventKind.Hop);
                return;
            }
        }
        if (input.Back && input.Stick == 0)
        {
            if (backMs == 0 || backMs >= RewindAfterMs) Rewind();
            backMs = backMs >= RewindAfterMs ? RewindAfterMs - RewindEveryMs : backMs + ms;
            return;
        }
        // A tap is one step; holding the stick a moment longer keeps walking.
        if (input.Stick == 0 || stepped && stickMs < RepeatAfterMs) return;
        stepped = true;
        var start = Now.Clone();
        moved.Clear();
        if (!Moving(() => TinRules.Walk(Now, input.Stick, moved), Beat.Walk, WalkMs)) return;
        if (moved.Count > 0) beatMs = PushMs;
        history.Push(start);
        Say(moved.Count > 0 ? TinEventKind.Push : TinEventKind.Step);
    }

    // What follows the beat that just finished.
    private void Next(TinInput input)
    {
        if (Beat == Beat.Dead)
        {
            Restore(history.Pop());
            return;
        }
        if (Now.Dead != Death.None) { Die(); return; }
        if (Beat is Beat.Rise or Beat.Drift && drifts < 2)
        {
            // The hop carries on across while the stick is held; a hop made with it held always goes at least one.
            var d = input.Stick != 0 ? input.Stick : drifts == 0 ? hopDir : 0;
            if (drifts == 1 && d != hopDir) d = 0;
            if (d != 0 && Moving(() => TinRules.Drift(Now, d), Beat.Drift, DriftMs))
            {
                hopDir = d;
                drifts++;
                return;
            }
        }
        if (Beat != Beat.Fall) { fell = 0; falling.Clear(); }
        moved.Clear();
        if (Moving(() => TinRules.Fall(Now, moved), Beat.Fall, Math.Max(FastFallMs, FirstFallMs - fell * 9)))
        {
            fell++;
            Landed();
            return;
        }
        Landed();
        if (Now.Dead != Death.None) { Die(); return; }
        if (fell > 0) Say(TinEventKind.Land);
        if (Now.Cleared)
        {
            Beat = Beat.Done;
            Say(TinEventKind.Cleared);
            return;
        }
        Beat = Beat.Rest;
        (FromX, FromY) = (Now.X, Now.Y);
    }

    // Cubes that fell last beat and not this one have hit something.
    private void Landed()
    {
        var now = moved.Select(m => (m.X, m.Y)).ToHashSet();
        foreach (var (x, y) in falling)
            if (!moved.Any(m => m.FromX == x && m.FromY == y) && Now[x, y] == 'B') Say(TinEventKind.CubeLand, x, y);
        falling.Clear();
        falling.UnionWith(now);
    }

    private bool Moving(Func<bool> rule, Beat beat, double ms)
    {
        int x = Now.X, y = Now.Y, sweets = Now.SweetsLeft;
        var cherry = Now.Cherry;
        var squashed = Now.Dead == Death.Squashed;
        if (!rule()) return false;
        Begin(beat, ms, x, y);
        if (Now.Dead != Death.Squashed && !squashed && Now.SweetsLeft < sweets) Say(TinEventKind.Sweet);
        if (Now.Cherry && !cherry) Say(TinEventKind.Cherry);
        return true;
    }

    private void Begin(Beat beat, double ms, int fromX, int fromY)
    {
        if (beat != Beat.Fall && beat != Beat.Walk) moved.Clear();
        Beat = beat;
        BeatAge = 0;
        beatMs = ms;
        (FromX, FromY) = (fromX, fromY);
    }

    private void Die()
    {
        Say(Now.Dead == Death.Singed ? TinEventKind.Singed : TinEventKind.Squashed);
        Begin(Beat.Dead, DeadMs, Now.X, Now.Y);
        pending = default;
    }

    private void Remember() => history.Push(Now.Clone());

    private void Rewind()
    {
        if (history.Count == 0) return;
        Restore(history.Pop());
        Say(TinEventKind.Rewind);
    }

    private void Restore(TinState s)
    {
        Now = s;
        Beat = Beat.Rest;
        (FromX, FromY) = (s.X, s.Y);
        moved.Clear();
        pending = default;
        RewindGlow = 1;
    }

    private void Say(TinEventKind kind) => Say(kind, Now.X, Now.Y);
    private void Say(TinEventKind kind, int x, int y) => Events.Add(new TinEvent(kind, x, y));
}
