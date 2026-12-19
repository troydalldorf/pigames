using System.Diagnostics;
using Core;
using Core.Inputs;
using Core.Scores;
using Core.Sounds;
using System.Drawing;
using Delvebound.Bits;

namespace Delvebound;

public enum DelveboundMode
{
    /// <summary>One hero; rooms hold 60% of the foes and the bell is weaker.</summary>
    Solo,
    /// <summary>Two heroes on one shared screen, from opposite sides of the table.</summary>
    Coop,
}

/// <summary>
/// Delvebound: an original co-op dungeon crawler. Each game starts at the camp, where each seat
/// wears, enchants and melts gear and the danger tier is picked; then one delve of the Rootcellar,
/// eight rooms that seal while they're fought and the Hollow Bell at the bottom; then the
/// spoils. Heroes, their levels, sparks and packs are saved between games. Stick moves, Red
/// strikes (hold to wind up a spin), Green shoots, Blue rolls, Red and Green together fire the
/// relic. Runs in fixed 60-a-second ticks timed by a clock.
/// </summary>
public partial class DelveboundGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int TicksPerSecond = Field.Tps;
    private const double TickMs = 1000.0 / TicksPerSecond;
    private const int DescendTicks = 100, OutroTicks = 260, SalvageTicks = 36;

    public enum Phase { Camp, Descend, Delve, Outro, Results }

    private readonly DelveboundMode mode;
    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly string? savePath;
    private readonly Seat[] seats = { new(), new() };
    private double lastMs = double.NaN, accumulatedMs;
    private readonly MusicLoop music = new();
    private int tick, phaseTicks;

    public DelveboundGame(DelveboundMode mode = DelveboundMode.Solo, Func<double>? clockMs = null, Random? random = null, SaveData? save = null, bool useSaves = true)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        if (useSaves && save == null)
        {
            try
            {
                var root = Path.GetDirectoryName(HighScoreTable.Directory) ?? ".";
                savePath = Path.Combine(root, "saves", "delvebound.json");
            }
            catch
            {
                savePath = null;
            }
        }
        Save = save ?? SaveData.Load(savePath);
        Tier = MaxTier;
        fireworks = new Core.Effects.Fireworks(random: new Random(this.random.Next()));
        InitCampFx();
    }

    public bool TwoSeats => mode == DelveboundMode.Coop;
    public int SeatCount => TwoSeats ? 2 : 1;

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => TwoSeats ? "delvebound-coop" : "delvebound-1p";
    public string HighScoreTitle => TwoSeats ? "DELVEBOUND 2P" : "DELVEBOUND";
    public int FinalScore => Field?.Score ?? 0;

    // Read-only views, for tests and tools.
    public SaveData Save { get; }
    public Field? Field { get; private set; }
    public Phase Now { get; private set; } = Phase.Camp;
    public int Tier { get; private set; }
    public int MaxTier => Math.Max(1, Enumerable.Range(0, SeatCount).Max(i => Save.Seats[i].Cleared) + 1);
    public int Ticks => tick;

    public CampView CampViewFor(int id) => new(Save.Seats[id], seats[id].Cursor, Tier, MaxTier, seats[id].Ready, true, seats[id].SalvageHold);

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => Read(0, console);

    /// <summary>The far seat's stick is turned round, so pushing away from you moves away from you.</summary>
    public void Handle2PInput(IPlayerConsole console)
    {
        if (TwoSeats) Read(1, new PlayerConsoleInversionDecorator(console));
    }

    private void Read(int id, IPlayerConsole console)
    {
        var s = seats[id];
        var stick = console.ReadJoystick();
        var b = console.ReadButtons();
        s.In.Dx = stick.IsLeft() ? -1 : stick.IsRight() ? 1 : 0;
        s.In.Dy = stick.IsUp() ? -1 : stick.IsDown() ? 1 : 0;
        s.In.Red = b.IsRedPushed();
        s.In.Green = b.IsGreenPushed();
        s.In.Blue = b.IsBluePushed();
        // Latch presses that come and go between ticks.
        if (s.In.Red) s.RedSeen = true;
        if (s.In.Green) s.GreenSeen = true;
        if (s.In.Blue) s.BlueSeen = true;
        Lights(id, console);
    }

    private void Lights(int id, IPlayerConsole console)
    {
        var s = seats[id];
        (bool R, bool G, bool B) want;
        if (Now == Phase.Camp)
        {
            var p = Save.Seats[id];
            var item = s.Cursor < 4 ? p.Worn((Slot)s.Cursor) : s.Cursor - 4 < p.Pack.Count ? p.Pack[s.Cursor - 4] : null;
            var canRed = !s.Ready && item != null && (s.Cursor >= 4 || p.Sparks >= Gear.EnchantCost(item));
            want = (canRed, s.Ready || tick / 20 % 2 == 0, !s.Ready && s.Cursor >= 4);
        }
        else if (Now == Phase.Delve && Field != null && id < Field.Heroes.Length)
        {
            var h = Field.Heroes[id];
            var live = !h.Down && !Field.Over;
            var relic = live && h.RelicCd == 0 && tick / 15 % 2 == 0;
            want = (live, live && h.Ammo > 0 && !relic, live && h.RollCd == 0);
            if (relic) want = (true, true, want.B);
        }
        else want = (false, Now == Phase.Results && phaseTicks > 150, false);
        if (want == s.LightsShown && tick - s.LightsAt < TicksPerSecond / 2) return;
        console.LightButtons(red: want.R, green: want.G, blue: want.B, yellow: false);
        s.LightsShown = want;
        s.LightsAt = tick;
    }

    private HeroInput Take(Seat s)
    {
        var i = s.In;
        i.Red |= s.RedSeen;
        i.Green |= s.GreenSeen;
        i.Blue |= s.BlueSeen;
        s.RedSeen = s.GreenSeen = s.BlueSeen = false;
        return i;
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
        PlayMusic();
    }

    /// <summary>The camp's tune, then the delve's: quicker while a room is sealed, with the Bell's own when it wakes. Silent once the delve is over.</summary>
    private void PlayMusic()
    {
        if (Now == Phase.Camp) music.Play(DelveboundMusic.Camp, 0, 0.4f);
        else if (Now == Phase.Descend) music.Play(DelveboundMusic.Delve, 0, 0.4f);
        else if (Now == Phase.Delve && Field is { Over: false } f)
        {
            if (f.Boss is { Dead: false } bell) music.Play(DelveboundMusic.Bell, bell.Phase == 2 ? 1 : 0);
            else music.Play(DelveboundMusic.Delve, f.Current != null ? 1 : 0);
        }
    }

    private readonly HeroInput[] inputs = new HeroInput[2];

    private void Tick()
    {
        tick++;
        phaseTicks++;
        StepFx();
        switch (Now)
        {
            case Phase.Camp:
                StepCamp();
                break;
            case Phase.Descend:
                for (var i = 0; i < SeatCount; i++) Take(seats[i]);
                if (phaseTicks == DescendTicks / 2) StartDelve();
                if (phaseTicks >= DescendTicks) Go(Phase.Delve);
                break;
            case Phase.Delve:
            {
                var f = Field!;
                for (var i = 0; i < f.Heroes.Length; i++) inputs[i] = Take(seats[i]);
                f.Step(inputs.AsSpan(0, f.Heroes.Length));
                foreach (var e in f.Events) OnEvent(e);
                Ambience();
                if (f.Over) EndDelve();
                break;
            }
            case Phase.Outro:
                for (var i = 0; i < SeatCount; i++) Take(seats[i]);
                Array.Clear(inputs);
                Field!.Step(inputs.AsSpan(0, Field.Heroes.Length));
                foreach (var e in Field.Events) OnEvent(e);
                if (Field.Won && phaseTicks % 30 == 0 && phaseTicks < OutroTicks - 40) Celebrate();
                if (phaseTicks >= OutroTicks) Go(Phase.Results);
                break;
            case Phase.Results:
            {
                var press = false;
                for (var i = 0; i < SeatCount; i++) press |= Take(seats[i]).Green;
                if (State == GameOverState.None && ((press && phaseTicks > 150) || phaseTicks > 900))
                    State = Field!.Won ? (TwoSeats ? GameOverState.TeamWins : GameOverState.Player1Wins) : GameOverState.EndOfGame;
                break;
            }
        }
    }

    private void Go(Phase p)
    {
        Now = p;
        phaseTicks = 0;
    }

    private void StartDelve()
    {
        var profiles = Save.Seats;
        Field = new Field(TwoSeats ? FieldMode.Coop : FieldMode.Solo, profiles, Tier, random.Next());
        BuildWorld();
        Banner("ROOTCELLAR", $"DANGER {Tier}", Gold, 220);
        Play(Sfx.Whoosh, 0.5f);
    }

    private void EndDelve()
    {
        var f = Field!;
        foreach (var h in f.Heroes)
        {
            h.Profile.Delves++;
            if (f.Won) h.Profile.Wins++;
        }
        Save.Save(savePath);
        Go(Phase.Outro);
        if (f.Won)
        {
            Banner("DELVE CLEAR", $"DANGER {Tier + 1} OPEN", Gold, OutroTicks);
            Play(Sfx.Arcade.Win, 0.7f);
            Celebrate();
        }
        else
        {
            Banner("THE DARK WINS", "LOOT KEPT", Color.FromArgb(255, 90, 70), OutroTicks);
            Play(Sfx.Arcade.Lose, 0.6f);
        }
    }

    // ---------- Camp ----------

    private void StepCamp()
    {
        var any = false;
        for (var id = 0; id < SeatCount; id++)
        {
            var s = seats[id];
            var i = Take(s);
            var p = Save.Seats[id];
            var count = 4 + p.Pack.Count;
            if (s.MsgT > 0) s.MsgT--;
            if (s.Bump > 0) s.Bump--;
            var red = i.Red && !s.Was.Red;
            var green = i.Green && !s.Was.Green;
            var horiz = i.Dx != 0 && (s.Was.Dx != i.Dx || ++s.Repeat > 16);
            if (s.Was.Dx != i.Dx) s.Repeat = 0;
            else if (horiz) s.Repeat = 10;
            var vert = i.Dy != 0 && s.Was.Dy != i.Dy;
            s.Was = i;
            if (green)
            {
                s.Ready = !s.Ready;
                Play(s.Ready ? Sfx.Select : Sfx.Back, 0.45f);
                any = true;
            }
            if (s.Ready) { s.SalvageHold = 0; continue; }
            if (horiz)
            {
                s.Cursor = (s.Cursor + i.Dx + count) % count;
                s.SalvageHold = 0;
                Play(Sfx.Tick, 0.35f);
            }
            if (vert)
            {
                var t = Math.Clamp(Tier - i.Dy, 1, MaxTier);
                if (t != Tier) { Tier = t; Play(Sfx.Arcade.ModeChange, 0.4f); }
                else Play(Sfx.Error, 0.25f);
            }
            s.Cursor = Math.Clamp(s.Cursor, 0, count - 1);
            if (red)
            {
                if (s.Cursor < 4)
                {
                    var item = p.Worn((Slot)s.Cursor);
                    var cost = Gear.EnchantCost(item);
                    if (p.Sparks >= cost)
                    {
                        p.Sparks -= cost;
                        item.Power++;
                        Say(id, $"POWER {item.Power}", Gold);
                        s.Bump = 20;
                        CampBurst(id, Gold);
                        Play(Sfx.PowerUp, 0.5f);
                        any = true;
                    }
                    else
                    {
                        Say(id, $"NEED {cost}", Color.FromArgb(255, 90, 70));
                        Play(Sfx.Error, 0.35f);
                    }
                }
                else
                {
                    var k = s.Cursor - 4;
                    var item = p.Pack[k];
                    var old = p.Worn(item.Slot);
                    p.Pack[k] = old;
                    p.Wear(item);
                    s.Cursor = (int)item.Slot;
                    s.Bump = 20;
                    Say(id, "WORN", RarityColor(item.Rarity));
                    CampBurst(id, RarityColor(item.Rarity));
                    Play(Sfx.Clang, 0.4f);
                    any = true;
                }
            }
            if (i.Blue && s.Cursor >= 4 && !s.SalvageDone)
            {
                if (++s.SalvageHold >= SalvageTicks)
                {
                    var k = s.Cursor - 4;
                    var item = p.Pack[k];
                    var v = Gear.SalvageValue(item);
                    p.Pack.RemoveAt(k);
                    p.Sparks += v;
                    s.SalvageHold = 0;
                    s.SalvageDone = true;
                    s.Cursor = Math.Min(s.Cursor, 3 + p.Pack.Count);
                    Say(id, $"+{v} SPARK", Ember);
                    CampBurst(id, Ember);
                    Play(Sfx.Break, 0.4f);
                    any = true;
                }
            }
            else if (!i.Blue)
            {
                s.SalvageHold = 0;
                s.SalvageDone = false;
            }
        }
        if (any) Save.Save(savePath);
        if (Enumerable.Range(0, SeatCount).All(k => seats[k].Ready))
        {
            Go(Phase.Descend);
            Play(Sfx.Arcade.GameStart, 0.6f);
        }
    }

    private void Say(int id, string text, Color color)
    {
        seats[id].Msg = text;
        seats[id].MsgColor = color;
        seats[id].MsgT = 90;
    }

    private sealed class Seat
    {
        public HeroInput In, Was;
        public bool RedSeen, GreenSeen, BlueSeen;
        public int Cursor, Repeat, SalvageHold, MsgT, Bump;
        public bool Ready, SalvageDone;
        public string Msg = "";
        public Color MsgColor;
        public (bool R, bool G, bool B) LightsShown = (true, true, true);
        public int LightsAt = -100;
    }
}
