using System.Diagnostics;
using System.Text.Json;
using Core;
using Core.Display;
using Core.Scores;
using Core.Sounds;
using Crossdeck.Bits;

namespace Crossdeck;

public enum CrossdeckMode { Coop, Solo }

/// <summary>
/// Crossdeck: a co-op deck-building card battler for two seats facing each other across the box.
/// Ember (the near seat) and the Warden (the far seat) climb three floors of monsters together.
/// Monsters show what they'll do next, pointed at the seat they'll hit; both players play cards at
/// the same time, set each other up (Mark, Cover, Relay, Crossfire), then press Ready.
///
/// Stick left and right picks a card, up and down picks the monster to aim at. Green plays,
/// Blue is Ready (or skip / leave / take back a vote on other screens), Red shows a card's rules.
/// Yellow pauses, as everywhere. In 1P the computer plays the Warden.
///
/// The run is saved on the map between rooms, so it can be continued after a pause-quit or a power cut.
/// Runs in fixed 60-per-second ticks timed by a clock, so its speed doesn't depend on the frame rate.
/// </summary>
public sealed class CrossdeckGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int TicksPerSecond = 60;
    private const double TickMs = 1000.0 / TicksPerSecond;
    private const int RepeatDelay = 16, RepeatEvery = 6;

    private readonly CrossdeckMode mode;
    private readonly Func<double> clockMs;
    private readonly List<Ev> events = new();
    private readonly View view;
    private readonly SeatInput[] inputs = { new(), new() };
    private readonly bool[][] was = { new bool[7], new bool[7] };
    private readonly int[][] held = { new int[4], new int[4] };
    private readonly Bot? partner;
    private readonly string? savePath;
    private readonly (bool G, bool B, bool R)[] lightsShown = { (true, true, true), (true, true, true) };
    private readonly int[] lightsWrittenAt = { -100, -100 };
    private double lastMs = double.NaN, accumulatedMs;
    private int ticks, endIn = -1;

    public CrossdeckGame(CrossdeckMode mode = CrossdeckMode.Coop, Func<double>? clockMs = null, int? seed = null, bool useSaves = true)
    {
        this.mode = mode;
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.clockMs = clockMs;
        var s = seed ?? Environment.TickCount & 0xffffff;
        if (useSaves)
        {
            try
            {
                var root = Path.GetDirectoryName(HighScoreTable.Directory) ?? ".";
                savePath = Path.Combine(root, "saves", mode == CrossdeckMode.Coop ? "crossdeck-coop.json" : "crossdeck-1p.json");
            }
            catch
            {
                savePath = null;
            }
        }
        Run = new Run(s, LoadSave());
        view = new View(new Random(s + 1));
        if (mode == CrossdeckMode.Solo) partner = new Bot(1, 1, s + 2, 14);
    }

    /// <summary>The run, for tests and tools.</summary>
    public Run Run { get; }

    /// <summary>The last frame's mean brightness, for the sim's power check.</summary>
    public float FrameMean => view.Mean;

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => mode == CrossdeckMode.Coop ? "crossdeck-coop" : "crossdeck-1p";
    public string HighScoreTitle => "CROSSDECK";
    public int FinalScore => Run.Score;

    public void HandleInput(IPlayerConsole console) => Read(0, console);

    /// <summary>
    /// The far seat's stick is read as it comes: it already points the way that player sees things,
    /// and their side of the panel is drawn turned round to match.
    /// </summary>
    public void Handle2PInput(IPlayerConsole console)
    {
        if (mode == CrossdeckMode.Coop) Read(1, console);
        else Light(1, console);
    }

    private void Read(int seat, IPlayerConsole console)
    {
        var stick = console.ReadJoystick();
        var b = console.ReadButtons();
        var inp = inputs[seat];
        bool[] dirs = { stick.IsLeft(), stick.IsRight(), stick.IsUp(), stick.IsDown() };
        for (var d = 0; d < 4; d++)
        {
            var tap = dirs[d] && !was[seat][d];
            if (dirs[d])
            {
                held[seat][d]++;
                if (held[seat][d] > RepeatDelay && (held[seat][d] - RepeatDelay) % RepeatEvery == 0) tap = true;
            }
            else held[seat][d] = 0;
            if (tap)
                switch (d)
                {
                    case 0: inp.Left = true; break;
                    case 1: inp.Right = true; break;
                    case 2: inp.Up = true; break;
                    default: inp.Down = true; break;
                }
            was[seat][d] = dirs[d];
        }
        bool[] btn = { b.IsGreenPushed(), b.IsBluePushed(), b.IsRedPushed() };
        if (btn[0] && !was[seat][4]) inp.Green = true;
        if (btn[1] && !was[seat][5]) inp.Blue = true;
        if (btn[2] && !was[seat][6]) inp.Red = true;
        for (var k = 0; k < 3; k++) was[seat][4 + k] = btn[k];
        Light(seat, console);
    }

    private void Light(int seat, IPlayerConsole console)
    {
        var lights = LightsFor(seat);
        if (lights == lightsShown[seat] && ticks - lightsWrittenAt[seat] < TicksPerSecond / 2) return;
        console.LightButtons(red: lights.R, green: lights.G, blue: lights.B, yellow: false);
        lightsShown[seat] = lights;
        lightsWrittenAt[seat] = ticks;
    }

    /// <summary>
    /// Button lights: Green is lit when there's something to play or pick, Blue while Ready (or skip,
    /// leave) is on offer, blinking when your partner is ready and waiting for you. Red when there's a card to read.
    /// </summary>
    public (bool G, bool B, bool R) LightsFor(int seat)
    {
        var r = Run;
        var u = r.Ui[seat];
        var blink = ticks / 12 % 2 == 0;
        switch (r.Phase)
        {
            case RPhase.Fight when r.Fight is { Phase: FPhase.Plan } f:
            {
                var h = r.Heroes[seat];
                if (h.Down || h.Ready) return (false, h.Ready && !h.Down, false);
                var targets = f.Targets(seat);
                var target = targets.Count > 0 ? targets[Math.Clamp(u.Target, 0, targets.Count - 1)] : null;
                var can = f.CanPlay(seat, u.Cursor, target);
                var partnerWaits = f.Partner(seat) is { Ready: true } p && !p.Down;
                return (can, !partnerWaits || blink, h.Hand.Count > 0);
            }
            case RPhase.Map:
                return (u.Vote < 0, u.Vote >= 0, false);
            case RPhase.Reward:
            case RPhase.Shop:
                return (!u.Done, !u.Done, !u.Done);
            case RPhase.Rest:
            case RPhase.Event:
                return (!u.Done, u.Sub == 1, u.Sub == 1);
            case RPhase.CharmGet:
                return (!u.Done, false, false);
            case RPhase.Title:
            case RPhase.FloorIntro:
            case RPhase.EventResult:
                return (true, false, false);
            default:
                return (false, false, false);
        }
    }

    public void Update()
    {
        var now = clockMs();
        if (double.IsNaN(lastMs)) lastMs = now - TickMs;
        accumulatedMs += Math.Min(200, now - lastMs);
        lastMs = now;
        var n = (int)(accumulatedMs / TickMs);
        accumulatedMs -= n * TickMs;
        for (var i = 0; i < Math.Min(n, 8); i++) Tick();
    }

    private void Tick()
    {
        ticks++;
        events.Clear();
        partner?.Think(Run, inputs[1]);
        Run.Step(inputs, events);
        foreach (var inp in inputs) inp.Clear();
        view.Tick(Run, events);
        foreach (var e in events) Sound(e);
        if (Run.SaveDue)
        {
            Run.SaveDue = false;
            Save();
        }
        if (Run.SaveDead)
        {
            Run.SaveDead = false;
            DeleteSave();
        }
        if (Run.Phase is RPhase.Won or RPhase.Lost && endIn < 0) endIn = Run.Phase == RPhase.Won ? 360 : 240;
        if (endIn > 0 && --endIn == 0 && State == GameOverState.None)
            State = Run.Phase == RPhase.Won ? GameOverState.TeamWins : GameOverState.EndOfGame;
    }

    public void Draw(IDisplay display) => view.Draw(display, Run);

    // ---------- Saving ----------

    private SaveData? LoadSave()
    {
        if (savePath == null || !File.Exists(savePath)) return null;
        try
        {
            var d = JsonSerializer.Deserialize<SaveData>(File.ReadAllText(savePath));
            return d != null && Run.Valid(d) ? d : null;
        }
        catch
        {
            return null;
        }
    }

    private void Save()
    {
        if (savePath == null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(savePath)!);
            var temp = savePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(Run.ToSave()));
            File.Move(temp, savePath, overwrite: true);
        }
        catch
        {
            // A save that fails just means the run can't be continued; the game goes on.
        }
    }

    private void DeleteSave()
    {
        if (savePath == null) return;
        try
        {
            if (File.Exists(savePath)) File.Delete(savePath);
        }
        catch
        {
            // Nothing to do: at worst the old run is offered again.
        }
    }

    // ---------- Sounds ----------

    private static void Sound(Ev e)
    {
        switch (e.Kind)
        {
            case EvKind.Play: Sfx.PlayVaried(Sfx.Card, 0.8f); break;
            case EvKind.HitMon:
                Sfx.PlayVaried(Sfx.Hit, Math.Min(1, 0.5f + e.V / 20f));
                if (e.Tag is "X2" or "+3" or "+6") Sfx.Play(Sfx.Combo, 0.7f);
                break;
            case EvKind.BurnTick: Sfx.PlayVaried(Sfx.SmallExplosion, 0.45f); break;
            case EvKind.Burn: Sfx.PlayVaried(Sfx.Whoosh, 0.45f); break;
            case EvKind.Kill: Sfx.PlayVaried(Sfx.Explosion, 0.6f); break;
            case EvKind.HitHero when e.Tag == null: Sfx.Play(Sfx.Hurt, 0.7f); break;
            case EvKind.Blocked: Sfx.PlayVaried(Sfx.Clang, 0.45f); break;
            case EvKind.GainBlock: Sfx.PlayVaried(Sfx.Place, 0.5f); break;
            case EvKind.Down: Sfx.Play(Sfx.Die, 0.8f); break;
            case EvKind.Revive:
            case EvKind.Heal:
            case EvKind.RestHeal: Sfx.Play(Sfx.PowerUp, 0.6f); break;
            case EvKind.Relay: Sfx.Play(Sfx.Swish, 0.7f); break;
            case EvKind.Ready: Sfx.Play(Sfx.Select, 0.5f); break;
            case EvKind.Unready:
            case EvKind.Unvote:
            case EvKind.Skip: Sfx.Play(Sfx.Back, 0.45f); break;
            case EvKind.Mark:
            case EvKind.Energy: Sfx.Play(Sfx.Pickup, 0.6f); break;
            case EvKind.Summon: Sfx.Play(Sfx.Spawn, 0.6f); break;
            case EvKind.Buff: Sfx.Play(Sfx.PowerDown, 0.5f); break;
            case EvKind.Weaken: Sfx.Play(Sfx.Freeze, 0.5f); break;
            case EvKind.Melt: Sfx.Play(Sfx.Zap, 0.7f); break;
            case EvKind.MonBlock: Sfx.PlayVaried(Sfx.Clang, 0.35f); break;
            case EvKind.MonHeal: Sfx.Play(Sfx.Pickup, 0.4f, 0.7f); break;
            case EvKind.Phase2: Sfx.Play(Sfx.Warning, 0.7f); break;
            case EvKind.TurnStart: Sfx.Play(Sfx.Card, 0.5f, 0.9f); break;
            case EvKind.MonsterTurn: Sfx.Play(Sfx.Beat, 0.4f); break;
            case EvKind.Won when e.Tag == null: Sfx.Play(Sfx.Clear, 0.7f); break;
            case EvKind.Cursor: Sfx.Play(Sfx.Tick, 0.45f); break;
            case EvKind.Inspect: Sfx.Play(Sfx.Click, 0.5f); break;
            case EvKind.Error:
            case EvKind.NoPlay: Sfx.Play(Sfx.Error, 0.5f); break;
            case EvKind.Vote:
            case EvKind.Choose:
            case EvKind.Pick: Sfx.Play(Sfx.Select, 0.55f); break;
            case EvKind.TieBreak: Sfx.Play(Sfx.Alarm, 0.5f); break;
            case EvKind.Travel: Sfx.Play(Sfx.Whoosh, 0.5f); break;
            case EvKind.Buy: Sfx.Play(Sfx.Coin, 0.6f); break;
            case EvKind.Charm: Sfx.Play(Sfx.Bonus, 0.6f); break;
            case EvKind.Upgrade: Sfx.Play(Sfx.LevelUp, 0.55f); break;
            case EvKind.Floor: Sfx.Play(Sfx.Go, 0.5f); break;
        }
    }
}
