using System.Diagnostics;
using System.Drawing;
using System.Text.Json;
using Core;
using Core.Display;
using Core.Scores;
using Core.Sounds;
using Tinmarch.Bits;

namespace Tinmarch;

public enum TinmarchMode
{
    /// <summary>One player, every job.</summary>
    Solo,
    /// <summary>One crowd, two selections (player 2's in orange), both using the level's shared job counts.</summary>
    Coop,
}

/// <summary>
/// Tinmarch: wind-up tin walkers march out of a hatch and keep walking. Give them jobs (block, dig, ram,
/// stair, brolly, climb, pop) to get enough of them to the door. Selection is all stick and buttons;
/// see <see cref="Picker"/>. Blue opens the job board, which pauses the level; held, blue fast-forwards.
///
/// A run goes through the twelve levels in order with three tries: a level ends when everyone is home or
/// lost (or by the board's END tile, the time limit, or when only blockers are left), and saving too few
/// costs a try. Score: 10 for each walker home, 100 for each level cleared. The furthest level reached is
/// remembered in ~/.arcade/tinmarch.json, and a run can start from any level up to it.
///
/// Runs in fixed 30-per-second ticks timed by a clock, so its speed doesn't depend on the frame rate.
/// </summary>
public class TinmarchGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int TicksPerSecond = 30, StartTries = 3, FastSpeed = 3;
    private const double TickMs = 1000.0 / TicksPerSecond;
    private const int ResultMinTicks = 45, ResultAutoTicks = 360, OverTicks = 150, BlockerGrace = 60;

    public enum Phase { Card, Play, Result, Over }

    private static readonly Job[] AllJobs = Enum.GetValues<Job>();

    private readonly TinmarchMode mode;
    private readonly Func<double> clockMs;
    private readonly string progressPath;
    private double lastMs = double.NaN, accumulatedMs;
    private int tick, phaseTicks, levelTicks, blockerTicks, frame, gained;
    private bool choosing = true, cleared, victory;
    private readonly Buttons[] held = new Buttons[2];
    private readonly JoystickDirection[] lastStick = new JoystickDirection[2];
    private readonly (bool R, bool G, bool B)?[] lightsShown = new (bool, bool, bool)?[2];
    private readonly int[] lightsAt = { -999, -999 };

    public TinmarchGame(TinmarchMode mode = TinmarchMode.Solo, Func<double>? clockMs = null, string? progressPath = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        this.progressPath = progressPath ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".arcade", "tinmarch.json");
        Reached = Math.Clamp(LoadReached(this.progressPath), 0, Levels.All.Length - 1);
        Pickers = mode == TinmarchMode.Coop
            ? new[] { new Picker(AllJobs), new Picker(AllJobs) }
            : new[] { new Picker(AllJobs) };
        Tries = StartTries;
        LevelIndex = Reached;
        StartLevel();
    }

    public bool Coop => mode == TinmarchMode.Coop;
    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => Coop ? "tinmarch-coop" : "tinmarch-1p";
    public string HighScoreTitle => "TINMARCH";
    public int FinalScore => Score;

    public World World { get; private set; } = null!;
    public View View { get; } = new();
    public Picker[] Pickers { get; }
    public Board Board { get; } = new();
    public Phase Now { get; private set; } = Phase.Card;
    public int LevelIndex { get; private set; }
    public int Reached { get; private set; }
    public int Tries { get; private set; }
    public int Score { get; private set; }
    public int Ticks => tick;
    public bool Fast => Now == Phase.Play && !Board.Open && Pickers.Any(p => p.FastForward);
    public int SecondsLeft => World.Level.Seconds - levelTicks / TicksPerSecond;

    private void StartLevel()
    {
        World = new World(Levels.All[LevelIndex], LevelIndex + 1);
        foreach (var p in Pickers)
        {
            p.Cursor = -1;
            p.Group.Clear();
            p.JobIndex = 0;
            p.LastX = World.Level.Hatches[0].X;
        }
        Board.Close();
        View.Snap(World, World.Level.Hatches[0].X);
        levelTicks = 0;
        blockerTicks = 0;
        Now = Phase.Card;
        phaseTicks = 0;
    }

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => Read(0, console);

    public void Handle2PInput(IPlayerConsole console)
    {
        if (Coop) Read(1, console);
    }

    private void Read(int i, IPlayerConsole console)
    {
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        var pressed = buttons & ~held[i];
        var stickWas = lastStick[i];
        held[i] = buttons;
        lastStick[i] = stick;
        var now = clockMs();
        var p = Pickers[i];

        switch (Now)
        {
            case Phase.Card:
                if (i == 0 && choosing && Reached > 0)
                {
                    var v = (stick.IsDown() ? 1 : 0) - (stick.IsUp() ? 1 : 0);
                    var was = (stickWas.IsDown() ? 1 : 0) - (stickWas.IsUp() ? 1 : 0);
                    if (v != 0 && v != was)
                    {
                        Sfx.Play(Sfx.Tick, 0.6f);
                        LevelIndex = ((LevelIndex - v) % (Reached + 1) + Reached + 1) % (Reached + 1);
                        StartLevel();
                    }
                }
                if (pressed.IsGreenPushed())
                {
                    Sfx.Play(Sfx.Select);
                    Now = Phase.Play;
                    phaseTicks = 0;
                    choosing = false;
                    foreach (var q in Pickers) q.ResetInput(JoystickDirection.None, Buttons.Green);
                    p.ResetInput(stick, buttons);
                }
                break;
            case Phase.Play:
                if (Board.Open)
                {
                    if (Board.Owner != i)
                    {
                        p.ResetInput(stick, buttons);
                        break;
                    }
                    var r = Board.Read(stick, buttons, now);
                    if (r == Board.Result.None) break;
                    if (r == Board.Result.Pick && Board.Current is { } job)
                    {
                        p.SelectJob(job);
                        Sfx.Play(Sfx.Select, 0.7f);
                    }
                    else Sfx.Play(Sfx.Back, 0.7f);
                    if (r == Board.Result.End) World.Ended = true;
                    Board.Close();
                    p.ResetInput(stick, buttons);
                    break;
                }
                p.Read(World, stick, buttons, now, View.Left, 64, mirrored: i == 1);
                if (p.WantsBoard)
                {
                    p.WantsBoard = false;
                    Board.OpenFor(i, p, stick, buttons);
                }
                break;
            case Phase.Result:
                if (pressed.IsGreenPushed() && phaseTicks >= ResultMinTicks) Advance();
                break;
        }
        Lights(i, console);
    }

    private void Lights(int i, IPlayerConsole console)
    {
        var p = Pickers[i];
        var play = Now == Phase.Play && (!Board.Open || Board.Owner == i);
        var lights = Now switch
        {
            Phase.Play => (R: play && p.Group.Count > 0, G: play && (Board.Open || p.Selected(World) != null && World.Charges[(int)p.Job] > 0), B: play),
            Phase.Card or Phase.Result => (R: false, G: true, B: false),
            _ => (R: false, G: false, B: false),
        };
        if (lights == lightsShown[i] && tick - lightsAt[i] < TicksPerSecond / 2) return;
        console.LightButtons(red: lights.R, green: lights.G, blue: lights.B, yellow: false);
        lightsShown[i] = lights;
        lightsAt[i] = tick;
    }

    // ---------- Ticks ----------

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
        phaseTicks++;
        switch (Now)
        {
            case Phase.Card:
                View.Follow(World, null);
                break;
            case Phase.Play:
                if (Board.Open)
                {
                    Board.Tick();
                    break;
                }
                var steps = Fast ? FastSpeed : 1;
                for (var s = 0; s < steps && !World.Over; s++)
                {
                    int homeBefore = World.Home, lostBefore = World.Lost;
                    World.Step();
                    if (World.Home > homeBefore) Sfx.PlayVaried(Sfx.Pickup, 0.8f);
                    if (World.Lost > lostBefore) Sfx.PlayVaried(Sfx.Hurt, 0.6f);
                    levelTicks++;
                    blockerTicks = World.OnlyBlockersLeft ? blockerTicks + 1 : 0;
                    if (blockerTicks > BlockerGrace || levelTicks >= World.Level.Seconds * TicksPerSecond) World.Ended = true;
                }
                foreach (var p in Pickers)
                {
                    p.Fix(World);
                    p.TickToast();
                }
                var lead = Pickers.OrderByDescending(p => p.MovedAt).First();
                View.Follow(World, lead.Selected(World)?.X ?? Pickers.Select(p => p.Selected(World)).FirstOrDefault(s => s != null)?.X);
                if (World.Over) Finish();
                break;
            case Phase.Result:
                if (phaseTicks >= ResultAutoTicks) Advance();
                break;
            case Phase.Over:
                if (phaseTicks == OverTicks)
                    State = victory && Coop ? GameOverState.TeamWins : GameOverState.EndOfGame;
                break;
        }
    }

    private void Finish()
    {
        cleared = World.Won;
        gained = World.Home * 10 + (cleared ? 100 : 0);
        Score += gained;
        if (cleared && LevelIndex + 1 > Reached && LevelIndex + 1 < Levels.All.Length)
        {
            Reached = LevelIndex + 1;
            SaveReached(progressPath, Reached);
        }
        if (!cleared) Tries--;
        Sfx.Play(cleared ? Sfx.LevelUp : Sfx.Miss);
        Board.Close();
        Now = Phase.Result;
        phaseTicks = 0;
    }

    private void Advance()
    {
        if (cleared)
        {
            if (LevelIndex + 1 >= Levels.All.Length)
            {
                victory = true;
                Now = Phase.Over;
                phaseTicks = 0;
                return;
            }
            LevelIndex++;
        }
        else if (Tries <= 0)
        {
            Now = Phase.Over;
            phaseTicks = 0;
            return;
        }
        StartLevel();
    }

    // ---------- Progress file ----------

    private static int LoadReached(string path)
    {
        try
        {
            if (!File.Exists(path)) return 0;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            return doc.RootElement.TryGetProperty("reached", out var r) ? r.GetInt32() : 0;
        }
        catch
        {
            return 0;
        }
    }

    private static void SaveReached(string path, int reached)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(new Dictionary<string, int> { ["reached"] = reached }));
        }
        catch
        {
            // The box carries on without it.
        }
    }

    // ---------- Drawing ----------

    private static readonly Color Gold = Look.Gold, Good = Look.Green, Bad = Color.FromArgb(255, 77, 77), GoColour = Color.FromArgb(61, 220, 106);

    public void Draw(IDisplay display)
    {
        frame++;
        var p2 = new RotatedDisplay(display);
        if (Now == Phase.Play && Board.Open)
        {
            View.DrawBoard(Board.Owner == 1 ? p2 : display, Board, World, frame);
            return;
        }

        View.DrawWorld(display, World, View.Left, 0, View.Rows, World.Tick, Now == Phase.Play ? Pickers : null, frame);
        View.DrawHud(display, World, Pickers[0], Fast, Now == Phase.Play ? SecondsLeft : -1, frame);
        if (Coop) View.DrawHud(p2, World, Pickers[1], Fast, Now == Phase.Play ? SecondsLeft : -1, frame);

        var lines = Now switch
        {
            Phase.Card => CardLines(),
            Phase.Result => ResultLines(),
            Phase.Over => OverLines(),
            _ => null,
        };
        if (lines == null) return;
        if (Coop)
        {
            // Each player reads their own copy, in the half of the screen nearest them.
            Card(display, lines, 34, 6);
            Card(p2, lines, 34, 6);
        }
        else Card(display, lines, 32 - lines.Length * 7 / 2, 7);
    }

    private (string, Color)[] CardLines()
    {
        var l = World.Level;
        var list = new List<(string, Color)>
        {
            ($"LEVEL {LevelIndex + 1}", Gold),
            (l.Name, Look.White),
            ($"SAVE {l.Need} OF {l.Count}", Color.FromArgb(125, 255, 160)),
        };
        if (!Coop) list.Add(($"TRIES {Tries}", Look.Dim));
        if (!Coop && choosing && Reached > 0) list.Add(("^V PICK LEVEL", Look.Dim));
        list.Add((frame % 40 < 28 ? "GREEN: GO" : "", GoColour));
        return list.ToArray();
    }

    private (string, Color)[] ResultLines()
    {
        var list = new List<(string, Color)>
        {
            (cleared ? "CLEARED!" : "TOO FEW", cleared ? Good : Bad),
            ($"HOME {World.Home}/{World.Level.Need}", Look.White),
            ($"+{gained}", Gold),
        };
        if (!cleared && !Coop) list.Add(($"TRIES {Tries}", Look.Dim));
        if (phaseTicks >= ResultMinTicks)
            list.Add((cleared ? LevelIndex + 1 >= Levels.All.Length ? "GREEN: FINISH" : "GREEN: NEXT" : Tries > 0 ? "GREEN: RETRY" : "GREEN: END", GoColour));
        return list.ToArray();
    }

    private (string, Color)[] OverLines() => new[]
    {
        (victory ? "ALL CLEAR!" : "GAME OVER", victory ? Good : Bad),
        ($"SCORE {Score}", Gold),
        ($"LEVEL {LevelIndex + 1}", Look.Dim),
    };

    /// <summary>A dark box with the lines centred, the first at row <paramref name="top"/>.</summary>
    private static void Card(IDisplay d, (string Text, Color Colour)[] lines, int top, int gap)
    {
        var bottom = Math.Min(58, top + lines.Length * gap);
        for (var y = Math.Max(0, top - 3); y < bottom; y++)
        for (var x = 2; x < 62; x++)
            d.SetPixel(x, y, Color.FromArgb(10, 8, 14));
        for (var i = 0; i < lines.Length; i++)
            if (lines[i].Text.Length > 0) Look.Centre(d, lines[i].Text, top + i * gap, lines[i].Colour);
    }
}
