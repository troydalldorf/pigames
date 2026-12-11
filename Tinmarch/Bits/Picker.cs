using Core;
using Core.Sounds;

namespace Tinmarch.Bits;

/// <summary>
/// One player's selection, driven by the stick and three buttons (yellow belongs to the runner's
/// pause menu). There's no cursor to steer: the stick steps through the walkers in the order they
/// stand on screen, rebuilt every time, so the selection stays on the same walker as they move.
///
/// Stick left/right: next walker that way, wrapping round; held, it repeats after 260 ms and speeds
/// up; a double-tap jumps to that end of the crowd. Up/down: the nearest walker on a higher or lower
/// ledge. Red: held while stepping, everyone passed joins the group; a tap adds or drops the selected
/// walker; a double-tap takes everyone in view. Green gives the current job to the group (or the
/// selected walker), nearest first, until the job runs out. Blue: a tap opens the job board; held,
/// fast-forward. Player 2 sits across the box, so their stick is mirrored.
/// </summary>
public sealed class Picker
{
    public const double RepeatDelay = 260, RepeatFirst = 140, RepeatFastest = 60, DoubleTap = 300, HoldForFast = 350;

    public readonly Job[] Jobs;
    public int JobIndex;
    public int Cursor = -1;
    public readonly HashSet<int> Group = new();
    public int LastX;
    public string Toast = "";
    public int ToastTicks;
    public bool FastForward;
    /// <summary>Set by a tap on blue; the game opens the board and clears it.</summary>
    public bool WantsBoard;
    /// <summary>Clock time of this player's last selection change, so the camera follows whoever moved last.</summary>
    public double MovedAt = double.NegativeInfinity;

    private JoystickDirection lastStick;
    private Buttons held;
    private int repeatDir;
    private double repeatAt, repeatGap;
    private readonly double[] tapAt = { double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity };
    private double blueAt, redAt = double.NegativeInfinity;
    private bool redMoved, redDouble;

    public Picker(Job[] jobs)
    {
        Jobs = jobs;
    }

    public Job Job => Jobs[JobIndex];

    public void SelectJob(Job job)
    {
        var i = Array.IndexOf(Jobs, job);
        if (i >= 0) JobIndex = i;
    }

    /// <summary>Forget held buttons and repeats, e.g. after the board closes.</summary>
    public void ResetInput(JoystickDirection stick, Buttons buttons)
    {
        lastStick = stick;
        held = buttons;
        repeatDir = 0;
        FastForward = false;
    }

    // ---------- Reading the controller ----------

    public void Read(World w, JoystickDirection stick, Buttons buttons, double now, int viewLeft, int viewWidth, bool mirrored)
    {
        int h = (stick.IsRight() ? 1 : 0) - (stick.IsLeft() ? 1 : 0);
        int v = (stick.IsDown() ? 1 : 0) - (stick.IsUp() ? 1 : 0);
        int lastH = (lastStick.IsRight() ? 1 : 0) - (lastStick.IsLeft() ? 1 : 0);
        int lastV = (lastStick.IsDown() ? 1 : 0) - (lastStick.IsUp() ? 1 : 0);
        lastStick = stick;
        if (mirrored)
        {
            h = -h; v = -v; lastH = -lastH; lastV = -lastV;
        }
        var pressed = buttons & ~held;
        var released = held & ~buttons;
        held = buttons;
        var red = buttons.IsRedPushed();

        // Red first, so a red press and a step in the same read both count.
        if (pressed.IsRedPushed())
        {
            redDouble = now - redAt < DoubleTap;
            redAt = now;
            redMoved = false;
            if (redDouble)
            {
                GrabView(w, viewLeft, viewWidth);
                Say(Group.Count == 0 ? "NOBODY" : $"ALL {Group.Count}");
            }
        }

        if (h != 0 && h != lastH)
        {
            var dir = h > 0 ? 1 : 2;
            var twice = now - tapAt[dir] < DoubleTap;
            tapAt[dir] = now;
            if (!red) Group.Clear();
            Move(w, h, toEnd: twice, grab: red);
            MovedAt = now;
            repeatDir = h;
            repeatAt = now + RepeatDelay;
            repeatGap = RepeatFirst;
        }
        else if (h != 0 && h == repeatDir && now >= repeatAt)
        {
            Move(w, h, toEnd: false, grab: red);
            MovedAt = now;
            repeatGap = Math.Max(RepeatFastest, repeatGap * 0.85);
            repeatAt = now + repeatGap;
        }
        if (h == 0) repeatDir = 0;

        if (v != 0 && v != lastV && h == 0)
        {
            if (!red) Group.Clear();
            Ledge(w, v, grab: red);
            MovedAt = now;
        }

        if (released.IsRedPushed() && !redMoved && !redDouble) Toggle(w);

        if (pressed.IsGreenPushed()) Apply(w);

        if (pressed.IsBluePushed()) blueAt = now;
        FastForward = buttons.IsBluePushed() && now - blueAt >= HoldForFast;
        if (released.IsBluePushed() && now - blueAt < HoldForFast) WantsBoard = true;
    }

    // ---------- Operations (also used directly by the sim) ----------

    /// <summary>Walkers that can be selected, in screen order: left to right, then top to bottom.</summary>
    public static List<Walker> Order(World w) =>
        w.Walkers.Where(x => x.Active).OrderBy(x => x.X).ThenBy(x => x.Y).ThenBy(x => x.Id).ToList();

    public Walker? Selected(World w)
    {
        var s = w.Find(Cursor);
        return s is { Active: true } ? s : null;
    }

    /// <summary>If the selected walker is gone, select the one nearest to where it was.</summary>
    public void Fix(World w)
    {
        var s = Selected(w);
        if (s != null)
        {
            LastX = s.X;
            return;
        }
        var list = Order(w);
        Cursor = list.Count == 0 ? -1 : list.OrderBy(x => Math.Abs(x.X - LastX)).ThenBy(x => x.Id).First().Id;
        Group.RemoveWhere(id => w.Find(id) is not { Active: true });
    }

    public void Move(World w, int dir, bool toEnd = false, bool grab = false)
    {
        Fix(w);
        var list = Order(w);
        if (list.Count == 0) return;
        if (grab && Cursor >= 0) Group.Add(Cursor);
        var i = list.FindIndex(x => x.Id == Cursor);
        i = toEnd ? (dir > 0 ? list.Count - 1 : 0) : ((i + dir) % list.Count + list.Count) % list.Count;
        if (Cursor != list[i].Id) Sfx.Play(Sfx.Tick, 0.5f);
        Cursor = list[i].Id;
        LastX = list[i].X;
        if (grab)
        {
            Group.Add(Cursor);
            redMoved = true;
        }
    }

    /// <summary>The nearest walker at least four pixels higher (dir -1) or lower (dir 1).</summary>
    public void Ledge(World w, int dir, bool grab = false)
    {
        Fix(w);
        var c = Selected(w);
        if (c == null) return;
        Walker? best = null;
        var bestScore = double.MaxValue;
        foreach (var x in Order(w))
        {
            var dy = x.Y - c.Y;
            if (dir < 0 ? dy > -4 : dy < 4) continue;
            var score = Math.Abs(x.X - c.X) + Math.Abs(dy) * 0.5;
            if (score < bestScore) { bestScore = score; best = x; }
        }
        if (best == null) return;
        Sfx.Play(Sfx.Tick, 0.5f, 1.2f);
        if (grab) Group.Add(Cursor);
        Cursor = best.Id;
        LastX = best.X;
        if (grab)
        {
            Group.Add(Cursor);
            redMoved = true;
        }
    }

    public void Toggle(World w)
    {
        Fix(w);
        if (Cursor < 0) return;
        if (!Group.Remove(Cursor)) Group.Add(Cursor);
        Sfx.Play(Sfx.Click, 0.7f);
    }

    public void GrabView(World w, int left, int width)
    {
        Group.Clear();
        foreach (var x in Order(w))
            if (x.X >= left && x.X < left + width) Group.Add(x.Id);
        if (Group.Count > 0 && !Group.Contains(Cursor)) Cursor = Order(w).First(x => Group.Contains(x.Id)).Id;
        if (Group.Count > 0) Sfx.Play(Sfx.Select, 0.8f);
    }

    /// <summary>Gives the job to the group, nearest the selection first; those left over flash red.</summary>
    public (int Gave, int Asked) Apply(World w)
    {
        Fix(w);
        var c = Selected(w);
        if (c == null) return (0, 0);
        var targets = (Group.Count > 0 ? Group.Select(w.Find) : new[] { c })
            .Where(x => x is { Active: true }).Select(x => x!)
            .OrderBy(x => Math.Abs(x.X - c.X)).ThenBy(x => x.Id).ToList();
        var gave = 0;
        foreach (var x in targets)
        {
            if (w.Give(x, Job)) gave++;
            else x.Refused = 14;
        }
        Sfx.Play(gave > 0 ? Sfx.Place : Sfx.Error, gave > 0 ? 1 : 0.6f);
        if (targets.Count > 1) Say($"{gave}/{targets.Count}");
        else if (gave == 0) Say(w.Charges[(int)Job] == 0 ? "0 LEFT" : "BUSY");
        Group.Clear();
        return (gave, targets.Count);
    }

    private void Say(string text)
    {
        Toast = text;
        ToastTicks = 30;
    }

    public void TickToast()
    {
        if (ToastTicks > 0) ToastTicks--;
    }
}
