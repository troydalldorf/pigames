using Core;

namespace Tinmarch.Bits;

/// <summary>
/// The job board: a full-screen display of the jobs that pauses the level. Blue opens it. A row of
/// tiles across the top shows every job this player has, with how many are left, plus an END tile
/// that finishes the level. Under them a little stage plays the selected job for real, with the same
/// rules as the level. Stick left/right moves along the tiles, green picks (END needs a second
/// green), blue or red goes back without changing anything.
/// </summary>
public sealed class Board
{
    public enum Result { None, Close, Pick, End }

    public const int StageRows = 28, LoopTicks = 300;

    public bool Open { get; private set; }
    public int Owner { get; private set; }
    public int Index;
    public bool Confirm;
    /// <summary>The tiles: this player's jobs, then null for END.</summary>
    public Job?[] Tiles = Array.Empty<Job?>();
    public World? Demo { get; private set; }
    public int DemoTicks { get; private set; }

    private Action<World>? cue;
    private int overFor;
    private JoystickDirection lastStick;
    private Buttons held;
    private int repeatDir;
    private double repeatAt;

    public Job? Current => Tiles.Length == 0 ? null : Tiles[Index];

    public void OpenFor(int owner, Picker p, JoystickDirection stick, Buttons buttons)
    {
        Open = true;
        Owner = owner;
        Tiles = p.Jobs.Select(j => (Job?)j).Append(null).ToArray();
        Index = p.JobIndex;
        Confirm = false;
        lastStick = stick;
        held = buttons;
        repeatDir = 0;
        StartDemo();
    }

    public void Close()
    {
        Open = false;
        Demo = null;
    }

    public Result Read(JoystickDirection stick, Buttons buttons, double now)
    {
        int h = (stick.IsRight() ? 1 : 0) - (stick.IsLeft() ? 1 : 0);
        int lastH = (lastStick.IsRight() ? 1 : 0) - (lastStick.IsLeft() ? 1 : 0);
        lastStick = stick;
        var pressed = buttons & ~held;
        held = buttons;

        if (h != 0 && h != lastH)
        {
            Step(h);
            repeatDir = h;
            repeatAt = now + 300;
        }
        else if (h != 0 && h == repeatDir && now >= repeatAt)
        {
            Step(h);
            repeatAt = now + 160;
        }
        if (h == 0) repeatDir = 0;

        if (pressed.IsGreenPushed())
        {
            if (Current != null) return Result.Pick;
            if (Confirm) return Result.End;
            Confirm = true;
        }
        if (pressed.IsBluePushed() || pressed.IsRedPushed()) return Result.Close;
        return Result.None;
    }

    public void Step(int dir)
    {
        Index = ((Index + dir) % Tiles.Length + Tiles.Length) % Tiles.Length;
        Confirm = false;
        StartDemo();
    }

    public void Tick()
    {
        if (!Open || Demo == null) return;
        Demo.Step();
        cue?.Invoke(Demo);
        DemoTicks++;
        overFor = Demo.Over ? overFor + 1 : 0;
        if (DemoTicks >= LoopTicks || overFor > 45) StartDemo();
    }

    private void StartDemo()
    {
        DemoTicks = 0;
        overFor = 0;
        (Demo, cue) = Current is { } job ? Demos.For(job) : (null, null);
    }
}

/// <summary>The little scenes the board plays, one per job, 64 wide and <see cref="Board.StageRows"/> tall.</summary>
public static class Demos
{
    private static int[] One(Job j)
    {
        var a = new int[7];
        a[(int)j] = 1;
        return a;
    }

    /// <summary>Gives <paramref name="job"/> to the first walker when it walks to <paramref name="x"/>.</summary>
    private static Action<World> At(Job job, int x) => w =>
    {
        var a = w.Walkers[0];
        if (a.Act == Act.Walk && a.X == x) w.Give(a, job);
    };

    public static (World, Action<World>?) For(Job job)
    {
        Level L(Action<Shaper> shape, Action<World> setup) =>
            new() { Name = job.ToString().ToUpperInvariant(), Width = 64, Jobs = One(job), Shape = shape, Setup = setup };

        return job switch
        {
            Job.Block => (new World(L(s => s.Ground(1, 62, 22), w =>
            {
                w.Spawn(32, 21, 1, Act.Block);
                w.Spawn(8, 21, 1, Act.Walk);
                w.Spawn(56, 21, -1, Act.Walk);
                w.Spawn(20, 21, -1, Act.Walk);
            })), null),
            Job.Dig => (new World(L(s =>
            {
                s.Ground(1, 62, 14);
                s.Fill(1, 26, 62, 2, Cell.Steel);
            }, w => w.Spawn(6, 13, 1, Act.Walk))), At(Job.Dig, 30)),
            Job.Ram => (new World(L(s =>
            {
                s.Ground(1, 62, 22);
                s.Fill(34, 10, 8, 12, Cell.Dirt);
            }, w => w.Spawn(6, 21, 1, Act.Walk))), At(Job.Ram, 31)),
            Job.Stair => (new World(L(s =>
            {
                s.Ground(1, 24, 22);
                s.Ground(34, 28, 22);
            }, w => w.Spawn(4, 21, 1, Act.Walk))), At(Job.Stair, 22)),
            Job.Brolly => (new World(L(s =>
            {
                s.Fill(1, 4, 22, 2, Cell.Steel);
                s.Ground(1, 62, 27);
            }, w =>
            {
                w.Spawn(8, 3, 1, Act.Walk);
                w.Spawn(2, 3, 1, Act.Walk);
            })), At(Job.Brolly, 12)),
            Job.Climb => (new World(L(s =>
            {
                s.Ground(1, 62, 22);
                s.Fill(34, 8, 6, 14, Cell.Dirt);
            }, w => w.Spawn(6, 21, 1, Act.Walk))), At(Job.Climb, 12)),
            _ => (new World(L(s => s.Ground(1, 62, 16), w => w.Spawn(6, 15, 1, Act.Walk))), At(Job.Pop, 14)),
        };
    }
}
