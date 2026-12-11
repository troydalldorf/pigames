using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Cards;
using Core.Effects;
using Core.Scores;
using Core.Sounds;

namespace Overspeed;

public enum OverspeedMode
{
    /// <summary>Two players, best of three laps.</summary>
    Versus,
    /// <summary>Player 1 against six computer rivals in a row, best of three laps each.</summary>
    Gauntlet,
    /// <summary>Player 1 alone, clearing a whole deck against the clock.</summary>
    Rush,
}

public enum OverspeedPhase { Intro, Play, LapOver, MatchOver }

/// <summary>
/// Overspeed: the card game Speed, flat out. No turns: both players slam cards from a five-card hand
/// onto shared centre piles at once, any card one rank above or below a pile's top (ace wraps to
/// king, suits don't matter). Empty your hand and stock first to win the lap; best of three.
///
///   Stick left/right: choose a card in your hand (it lifts a pixel).
///   Red: slam it onto the leftmost pile it fits.  Green: onto the rightmost.
///   Blue: dump it to the bottom of your stock (or destroy junk). A card that fits nowhere fumbles.
///
/// The lap climbs through four gears as cards are played: 2 piles, then 3, then the piles slide on
/// a conveyor, then OVERSPEED: 4 piles, a fast conveyor, and every pile reflipping every 4 s.
/// Quick plays chain (within 0.7 s): chains of 3, 5 and 8 throw junk into the rival's hand. Chaos
/// cards (BOMB, FREEZE, WILD, FLIP) go on any pile and leave it open to anything.
///
/// Player 2's half is drawn turned round, in their own coordinates, like Salvo Rush.
/// Runs in fixed 60-per-second steps timed by a clock.
/// </summary>
public partial class OverspeedGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int StepsPerSecond = 60;
    private const double StepMs = 1000.0 / StepsPerSecond;

    public const int HandSize = 5;
    public const int DealEach = 26;
    public const int LapsToWin = 2;
    public const int Handicap = 3;

    public const int RefillSteps = 9;          // 0.15 s
    public const int FumbleSteps = 27;         // 0.45 s
    public const int DumpSteps = 18;           // 0.3 s
    public const int JunkDumpSteps = 21;       // 0.35 s
    public const int ChainSteps = 42;          // 0.7 s
    public const int FreezeSteps = 96;         // 1.6 s
    public const int WildSteps = 90;           // 1.5 s
    public const int FlipSteps = 180;          // 3 s
    public const int RainSteps = 240;          // 4 s
    public const int PlayFlightSteps = 7;
    public const int JunkFlightSteps = 19;
    public const int IntroSteps = 80;
    public const int LapOverSteps = 150;
    public const int MatchOverSteps = 180;
    public const int RushSteps = 180 * StepsPerSecond;
    public const int RushJunkEvery = 6 * StepsPerSecond;
    private const int RepeatDelay = 14, RepeatEvery = 5, CrackSteps = 15;

    /// <summary>Cards played in the lap at which each gear starts (index = gear).</summary>
    public static readonly int[] GearAt = { 0, 0, 14, 30, 48 };
    private static readonly int[] PileCount = { 0, 2, 3, 3, 4 };
    private static readonly float[] ConveyorPxPerSec = { 0, 0, 0, 4, 9 };
    public static readonly int[] StallSteps = { 0, 96, 78, 60, 36 };

    public const int PileY = 25;

    internal static readonly Color[] PlayerColors = { Color.Empty, Color.FromArgb(255, 70, 40), Color.FromArgb(40, 140, 255) };
    internal static readonly Color[] GearColors =
    {
        Color.Empty, Color.FromArgb(63, 224, 255), Color.FromArgb(255, 210, 63), Color.FromArgb(255, 138, 42), Color.FromArgb(230, 20, 40),
    };

    private readonly OverspeedMode mode;
    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly Seat[] seats = { null!, new(1), new(2) };
    private readonly List<Pile> piles = new();
    private readonly List<Flight> flights = new();
    private readonly List<Banner> banners = new();
    private readonly Queue<PlayingCard> reserve = new();

    // Effects, in screen coordinates.
    private readonly Particles particles = new(gravity: 0f, maxParticles: 400);
    private readonly ScreenShake shake = new();
    private readonly ScreenFlash flash = new();
    private readonly List<Ring> rings = new();

    private double lastMs = double.NaN;
    private double accumulatedMs;
    private int step;
    private int phaseAt;
    private float conveyor;
    private int stuckSteps;
    private int rainAt;
    private int gearShiftAt = -999;
    private int lapWinner;
    private int lapStartStep;
    private int rushJunkAt;
    private int lap;

    // Gauntlet and Rush.
    private int rivalIndex;
    private int score;
    private int lapsPlayed;
    private bool rivalBeaten;

    public sealed class Seat
    {
        public Seat(int id) { Id = id; }
        public int Id { get; }
        public readonly SpeedCard?[] Hand = new SpeedCard?[HandSize];
        public readonly List<SpeedCard> Stock = new();
        public readonly int[] RefillAt = new int[HandSize];
        public int Cursor = 2;
        public int Chain, LastPlay = -999, FrozenUntil, FlippedUntil, LockUntil, FumbleAt = -999, Laps;
        public int Plays, Fumbles, JunkSent;
        public Pile? LastPile;
        public int ChainPopAt = -999, ChainPop;
        public SpeedBot? Bot;
        public bool Active = true;

        // Input.
        internal bool LeftWas, RightWas, RedWas, BlueWas, GreenWas = true;   // The menu starts games with Green.
        internal int HoldDir, HoldSteps;
        internal readonly Queue<Act> Pending = new();
        internal (bool Red, bool Green, bool Blue)? LightShown;
        internal int LightWrittenAt = int.MinValue;

        public int CardsLeft => Hand.Count(c => c != null) + Stock.Count;
        public int JunkHeld => Hand.Count(c => c is { IsJunk: true }) + Stock.Count(c => c.IsJunk);
        public SpeedCard? Selected => Hand[Cursor];
    }

    public sealed class Pile
    {
        public SpeedCard Top;
        /// <summary>The card drawn on top: the last to land, which trails Top while a card is in the air.</summary>
        public SpeedCard Shown;
        public int WildUntil;
        public float Base;
        public int FlipAt = -999;
        public int HitAt = -999;
        public int HitBy;
    }

    internal enum Act { Left, Right, Red, Green, Blue }

    private sealed class Flight
    {
        public SpeedCard Card;
        public float X0, Y0;
        public Pile? Pile;
        public int Victim;
        public int Owner;
        public int At, Steps;
        public bool Done;
    }

    private sealed record Banner(string Text, Color Color, int At, int Seat, int Life = 66);

    /// <param name="rival">Gauntlet: start at this rival (0-5). Test hook.</param>
    /// <param name="bots">Test hook: let the computer play these seats (1 and/or 2) with this style.</param>
    public OverspeedGame(OverspeedMode mode = OverspeedMode.Versus, Func<double>? clockMs = null, Random? random = null,
        int rival = 0, IReadOnlyDictionary<int, Rival>? bots = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        rivalIndex = Math.Clamp(rival, 0, Rivals.All.Count - 1);
        if (mode == OverspeedMode.Gauntlet) seats[2].Bot = new SpeedBot(Rivals.All[rivalIndex], new Random(this.random.Next()));
        if (mode == OverspeedMode.Rush) seats[2].Active = false;
        if (bots != null)
            foreach (var (seat, style) in bots)
                seats[seat].Bot = new SpeedBot(style, new Random(this.random.Next()));
        StartLap();
    }

    public GameOverState State { get; private set; } = GameOverState.None;

    public string HighScoreKey => mode == OverspeedMode.Rush ? "overspeed-rush" : "overspeed-1p";
    public string HighScoreTitle => mode == OverspeedMode.Rush ? "OVERSPEED RUSH" : "OVERSPEED";
    public int FinalScore => mode == OverspeedMode.Versus ? 0 : score;

    // ---------- Read-only views, for tests and tools ----------

    public OverspeedMode Mode => mode;
    public OverspeedPhase Phase { get; private set; }
    public int Steps => step;
    public int Gear { get; private set; } = 1;
    public int Plays { get; private set; }
    public int Lap => lap;
    public int LapsPlayed => lapsPlayed;
    public int LapStartStep => lapStartStep;
    public int Score => score;
    public int RivalIndex => rivalIndex;
    public Rival CurrentRival => Rivals.All[rivalIndex];
    public int LapWinner => lapWinner;
    public int Reflips { get; private set; }
    public int StuckSteps => stuckSteps;
    /// <summary>Chaos cards played so far, by kind.</summary>
    public Dictionary<ChaosKind, int> ChaosPlayed { get; } = new();
    public int Spits { get; private set; }
    public IReadOnlyList<Pile> Piles => piles;
    public Seat SeatOf(int player) => seats[player];
    public bool IsComputer(int player) => seats[player].Bot != null;
    public bool InPlay => Phase == OverspeedPhase.Play;
    public int RushStepsLeft => Math.Max(0, RushSteps - (step - lapStartStep));
    public bool InFlight(int victim) => flights.Any(f => !f.Done && f.Pile == null && f.Victim == victim);

    /// <summary>Where pile <paramref name="p"/>'s left edge is on screen, 0..64 (it wraps).</summary>
    public float PileX(Pile p) => ((p.Base + conveyor) % 64 + 64) % 64;

    public static bool Adjacent(int a, int b)
    {
        var d = Math.Abs(a - b);
        return d == 1 || d == 12;
    }

    public bool Fits(SpeedCard? card, Pile p) =>
        card is { IsJunk: false } c && (c.IsChaos || p.Top.IsChaos || p.WildUntil > step || Adjacent(c.Rank, p.Top.Rank));

    public bool CanMove(int player) => seats[player].Hand.Any(c => piles.Any(p => Fits(c, p)));

    /// <summary>The piles a card fits, ordered left to right as player <paramref name="player"/> sees them.</summary>
    public List<Pile> Targets(int player, SpeedCard? card)
    {
        var list = piles.Where(p => Fits(card, p)).OrderBy(p => PileX(p) + 4.5f).ToList();
        if (player == 2) list.Reverse();
        return list;
    }

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => PlayerInput(1, console);

    // Player 2's half is drawn turned round in their own coordinates, so their stick needs no turning.
    public void Handle2PInput(IPlayerConsole console) => PlayerInput(2, console);

    private void PlayerInput(int player, IPlayerConsole console)
    {
        var s = seats[player];
        if (!s.Active || s.Bot != null)
        {
            if (s.Active && s.LightShown != (false, false, false))
            {
                console.LightButtons(false, false, false, false);
                s.LightShown = (false, false, false);
            }
            return;
        }

        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        var left = stick.IsLeft();
        var right = stick.IsRight();
        var red = buttons.IsRedPushed();
        var green = buttons.IsGreenPushed();
        var blue = buttons.IsBluePushed();
        if (left && !s.LeftWas) s.Pending.Enqueue(Act.Left);
        if (right && !s.RightWas) s.Pending.Enqueue(Act.Right);
        var dir = left == right ? 0 : left ? -1 : 1;
        if (dir != s.HoldDir) { s.HoldDir = dir; s.HoldSteps = 0; }
        if (red && !s.RedWas) s.Pending.Enqueue(Act.Red);
        if (green && !s.GreenWas) s.Pending.Enqueue(Act.Green);
        if (blue && !s.BlueWas) s.Pending.Enqueue(Act.Blue);
        s.LeftWas = left;
        s.RightWas = right;
        s.RedWas = red;
        s.GreenWas = green;
        s.BlueWas = blue;

        var sel = s.Selected;
        var live = InPlay && step >= s.LockUntil && step >= s.FrozenUntil;
        var light = (live && piles.Any(p => Fits(sel, p)), false, live && sel is { IsJunk: true });
        light.Item2 = light.Item1;
        if (light == s.LightShown && step - s.LightWrittenAt < StepsPerSecond / 2) return;
        console.LightButtons(red: light.Item1, green: light.Item2, blue: light.Item3, yellow: false);
        s.LightShown = light;
        s.LightWrittenAt = step;
    }

    private void HumanStep(Seat s)
    {
        // Held stick repeats.
        if (s.HoldDir != 0)
        {
            s.HoldSteps++;
            if (s.HoldSteps >= RepeatDelay && (s.HoldSteps - RepeatDelay) % RepeatEvery == 0)
                s.Pending.Enqueue(s.HoldDir < 0 ? Act.Left : Act.Right);
        }
        while (s.Pending.Count > 0)
        {
            var a = s.Pending.Dequeue();
            if (!InPlay) continue;
            if (a is Act.Left or Act.Right)
            {
                var dx = a == Act.Left ? -1 : 1;
                if (step < s.FrozenUntil) { CrackIce(s); continue; }
                if (step < s.FlippedUntil) dx = -dx;
                MoveCursor(s, dx);
                continue;
            }
            if (step < s.FrozenUntil || step < s.LockUntil) continue;
            if (a == Act.Blue) Dump(s);
            else Slam(s, leftmost: a == Act.Red);
        }
    }

    internal void CrackIce(Seat s)
    {
        s.FrozenUntil = Math.Max(step, s.FrozenUntil - CrackSteps);
        particles.Burst(SlotScreenX(s, s.Cursor) + 4, SlotScreenY(s, s.Cursor) + 6, 8, 6, Color.FromArgb(150, 230, 255), 3);
        Sfx.PlayVaried(Sfx.Click, 0.4f);
    }

    internal void MoveCursor(Seat s, int dx)
    {
        var to = Math.Clamp(s.Cursor + dx, 0, HandSize - 1);
        if (to == s.Cursor) return;
        s.Cursor = to;
        Sfx.Play(Sfx.Tick, 0.35f);
    }

    // ---------- Update ----------

    public void Update()
    {
        var now = clockMs();
        if (double.IsNaN(lastMs)) lastMs = now - StepMs;
        accumulatedMs += Math.Min(200, now - lastMs);
        lastMs = now;
        var steps = (int)Math.Round(accumulatedMs / StepMs);
        accumulatedMs -= steps * StepMs;
        for (var i = 0; i < Math.Min(steps, 4); i++) Step();
    }

    private void Step()
    {
        step++;
        flash.Update();
        particles.Update();
        shake.Update();
        foreach (var r in rings) r.Update();
        rings.RemoveAll(r => !r.Active);
        banners.RemoveAll(b => step - b.At > b.Life);

        switch (Phase)
        {
            case OverspeedPhase.Intro:
                foreach (var s in ActiveSeats()) { s.Pending.Clear(); s.HoldSteps = 0; }
                if (step - phaseAt == IntroSteps - 20) Sfx.Play(Sfx.Beat);
                if (step - phaseAt >= IntroSteps) BeginPlay();
                break;
            case OverspeedPhase.Play:
                PlayStep();
                break;
            case OverspeedPhase.LapOver:
                if (step - phaseAt >= LapOverSteps) AfterLap();
                break;
            case OverspeedPhase.MatchOver:
                if (step - phaseAt >= MatchOverSteps) Finish();
                break;
        }
    }

    private IEnumerable<Seat> ActiveSeats() => seats.Skip(1).Where(s => s.Active);

    private void SetPhase(OverspeedPhase p)
    {
        Phase = p;
        phaseAt = step;
    }

    public int PhaseSteps => step - phaseAt;

    // ---------- Laps ----------

    private PlayingCard DrawReserve()
    {
        if (reserve.Count == 0)
            foreach (var c in Shuffle(PlayingCard.Deck().ToList())) reserve.Enqueue(c);
        return reserve.Dequeue();
    }

    private List<T> Shuffle<T>(List<T> list)
    {
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = random.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
        return list;
    }

    private SpeedCard RandomChaos() => SpeedCard.Of((ChaosKind)(1 + random.Next(4)));

    private void StartLap()
    {
        lap++;
        reserve.Clear();
        piles.Clear();
        flights.Clear();
        conveyor = 0;
        Gear = 1;
        Plays = 0;
        stuckSteps = 0;
        rainAt = 0;
        var deck = Shuffle(PlayingCard.Deck().ToList()).Select(SpeedCard.Of).ToList();

        foreach (var s in ActiveSeats())
        {
            var mine = mode == OverspeedMode.Rush ? deck : deck.Skip((s.Id - 1) * DealEach).Take(DealEach).ToList();
            if (mode != OverspeedMode.Rush && lap > 1 && lapWinner == s.Id)
                for (var k = 0; k < Handicap; k++) mine.Add(SpeedCard.Of(DrawReserve()));
            Shuffle(mine);
            // Two chaos cards, somewhere in the first two thirds of the stock.
            for (var k = 0; k < 2; k++) mine.Insert(8 + random.Next(Math.Max(1, mine.Count * 2 / 3 - 8)), RandomChaos());
            s.Stock.Clear();
            for (var i = 0; i < HandSize; i++)
            {
                s.Hand[i] = mine[0];
                mine.RemoveAt(0);
                s.RefillAt[i] = 0;
            }
            s.Stock.AddRange(mine);
            s.Cursor = 2;
            s.Chain = 0;
            s.LastPlay = -999;
            s.FrozenUntil = s.FlippedUntil = s.LockUntil = 0;
            s.Pending.Clear();
            s.LastPile = null;
            s.Bot?.Reset();
        }

        var startGear = mode == OverspeedMode.Rush ? 4 : 1;
        for (var i = 0; i < PileCount[startGear]; i++) AddPile();
        Layout();
        Gear = startGear;
        SetPhase(OverspeedPhase.Intro);
    }

    private void BeginPlay()
    {
        lapStartStep = step;
        rushJunkAt = step + RushJunkEvery;
        foreach (var p in piles) p.FlipAt = step;
        SetPhase(OverspeedPhase.Play);
        Sfx.Play(Sfx.Go);
        BannerAll("GO!", Color.White, 30);
    }

    private void AddPile()
    {
        var c = SpeedCard.Of(DrawReserve());
        piles.Add(new Pile { Top = c, Shown = c, FlipAt = step });
    }

    private void Layout()
    {
        var n = piles.Count;
        for (var i = 0; i < n; i++) piles[i].Base = 64f / n * (i + 0.5f) - 4.5f;
    }

    private void EndLap(int winner)
    {
        lapWinner = winner;
        lapsPlayed++;
        flights.Clear();
        if (mode == OverspeedMode.Rush)
        {
            var cleared = winner == 1;
            if (cleared) score += RushStepsLeft / StepsPerSecond * 20;
            flash.Start(4, ColorFx.Dim(GearColors[4], 0.3f));
            BannerAll(cleared ? "CLEARED!" : "TIME!", cleared ? PlayerColors[1] : Color.White, MatchOverSteps);
            Sfx.Play(cleared ? Sfx.BigClear : Sfx.Alarm);
            SetPhase(OverspeedPhase.MatchOver);
            return;
        }

        seats[winner].Laps++;
        var loser = seats[3 - winner];
        if (mode == OverspeedMode.Gauntlet && winner == 1) score += 500 + 20 * loser.CardsLeft;
        var matchDone = seats[winner].Laps >= LapsToWin;
        shake.Start(12, 2);
        flash.Start(4, ColorFx.Dim(PlayerColors[winner], 0.3f));
        rings.Add(new Ring(32, winner == 1 ? 56 : 7, 1.6f, 44) { Color = PlayerColors[winner], AltColor = ColorFx.Dim(PlayerColors[winner], 0.4f) });
        var text = matchDone ? $"P{winner} WINS" : $"P{winner} LAP";
        if (mode == OverspeedMode.Gauntlet) text = winner == 1 ? (matchDone ? "BEATEN!" : "YOUR LAP") : (matchDone ? "KNOCKED OUT" : CurrentRival.Name + " LAP");
        BannerAll(text, PlayerColors[winner], matchDone ? LapOverSteps + MatchOverSteps : LapOverSteps);
        Sfx.Play(matchDone ? Sfx.BigClear : Sfx.LevelUp);
        SetPhase(OverspeedPhase.LapOver);
    }

    private void AfterLap()
    {
        var w = seats[lapWinner];
        if (w.Laps < LapsToWin)
        {
            StartLap();
            return;
        }
        if (mode == OverspeedMode.Gauntlet && lapWinner == 1)
        {
            score += 1000 * (rivalIndex + 1);
            if (rivalIndex + 1 < Rivals.All.Count)
            {
                rivalIndex++;
                rivalBeaten = true;
                seats[1].Laps = seats[2].Laps = 0;
                lapWinner = 0;
                seats[2].Bot = new SpeedBot(CurrentRival, new Random(random.Next()));
                lap = 0;
                StartLap();
                return;
            }
        }
        SetPhase(OverspeedPhase.MatchOver);
    }

    private void Finish()
    {
        State = mode switch
        {
            OverspeedMode.Rush => GameOverState.EndOfGame,
            _ when seats[1].Laps >= LapsToWin && (mode != OverspeedMode.Gauntlet || rivalIndex == Rivals.All.Count - 1) => GameOverState.Player1Wins,
            _ => GameOverState.Player2Wins,
        };
    }

    /// <summary>True once a gauntlet rival has been beaten (for the intro's text).</summary>
    public bool RivalBeaten => rivalBeaten;

    // ---------- Play ----------

    private void PlayStep()
    {
        var g = Gear;
        conveyor += ConveyorPxPerSec[g] / StepsPerSecond;

        foreach (var s in ActiveSeats())
        {
            for (var i = 0; i < HandSize; i++)
                if (s.Hand[i] == null && step >= s.RefillAt[i] && s.Stock.Count > 0)
                {
                    s.Hand[i] = s.Stock[0];
                    s.Stock.RemoveAt(0);
                }
            if (s.Bot != null) s.Bot.Step(this, s);
            else HumanStep(s);
        }

        foreach (var f in flights)
        {
            if (f.Done || step < f.At + f.Steps) continue;
            f.Done = true;
            if (f.Pile != null)
            {
                f.Pile.Shown = f.Card;
                f.Pile.HitAt = step;
                f.Pile.HitBy = f.Owner;
                var x = PileX(f.Pile) + 4.5f;
                particles.Burst(x, PileY + 6, 10, 12, PlayerColors[f.Owner], 6);
            }
            else
            {
                TakeJunk(seats[f.Victim]);
                Sfx.PlayVaried(Sfx.Thud, 0.5f);
                shake.Start(4, 1);
            }
        }
        flights.RemoveAll(f => f.Done);

        // Spit: when nobody can move, every pile reflips.
        var stuck = ActiveSeats().All(s => !CanMove(s.Id)) && !flights.Any(f => f.Pile != null);
        stuckSteps = stuck ? stuckSteps + 1 : 0;
        if (stuckSteps > StallSteps[Gear])
        {
            Spits++;
            Reflip("SPIT");
            stuckSteps = 0;
        }

        if (Gear == 4)
        {
            rainAt++;
            if (rainAt >= RainSteps)
            {
                rainAt = 0;
                Reflip(null);
            }
        }

        if (mode == OverspeedMode.Rush)
        {
            if (step >= rushJunkAt)
            {
                rushJunkAt = step + RushJunkEvery;
                flights.Add(new Flight { Card = SpeedCard.Junk, X0 = 27, Y0 = 0, Victim = 1, Owner = 2, At = step, Steps = JunkFlightSteps });
                Sfx.Play(Sfx.EnemyShot, 0.5f);
            }
            if (RushStepsLeft == 0) { EndLap(0); return; }
        }

        foreach (var s in ActiveSeats())
            if (s.CardsLeft == 0 && !InFlight(s.Id))
            {
                EndLap(s.Id);
                return;
            }
    }

    /// <summary>Slams the selected card onto the leftmost (or rightmost) pile it fits, as this player sees them.</summary>
    internal bool Slam(Seat s, bool leftmost)
    {
        var slot = s.Cursor;
        var c = s.Hand[slot];
        if (c == null) return false;
        var targets = Targets(s.Id, c);
        if (targets.Count == 0)
        {
            Fumble(s);
            return false;
        }
        if (step < s.FlippedUntil) leftmost = !leftmost;
        var pile = leftmost ? targets[0] : targets[^1];
        var card = c.Value;
        pile.Top = card;
        s.LastPile = pile;
        pile.WildUntil = card.IsChaos ? 0 : pile.WildUntil;
        s.Hand[slot] = null;
        s.RefillAt[slot] = step + RefillSteps;
        flights.Add(new Flight { Card = card, X0 = SlotScreenX(s, slot), Y0 = SlotScreenY(s, slot), Pile = pile, Owner = s.Id, At = step, Steps = PlayFlightSteps });
        Plays++;
        s.Plays++;
        stuckSteps = 0;

        s.Chain = step - s.LastPlay <= ChainSteps ? s.Chain + 1 : 1;
        s.LastPlay = step;
        if (s.Chain >= 2) { s.ChainPop = s.Chain; s.ChainPopAt = step; }
        Sfx.Play(Sfx.Card, 0.8f, 1 + 0.06f * Math.Min(s.Chain - 1, 12));
        if (mode == OverspeedMode.Rush) score += 10 + (s.Chain >= 3 ? 5 * s.Chain : 0);

        var send = s.Chain switch { 3 => 1, 5 => 2, 8 => 3, > 8 when (s.Chain - 8) % 3 == 0 => 1, _ => 0 };
        var name = s.Chain switch { 3 => "RUN", 5 => "BLAZE", 8 => "OVERSPEED", _ => null };
        if (name == "OVERSPEED") { BannerAll(name, PlayerColors[s.Id]); flash.Start(3, ColorFx.Dim(PlayerColors[s.Id], 0.25f)); }
        else if (name != null) BannerFor(s.Id, name, PlayerColors[s.Id]);
        if (send > 0)
        {
            Sfx.Play(Sfx.Combo, 0.7f);
            if (mode == OverspeedMode.Rush) score += 50 * send;
            else for (var k = 0; k < send; k++) SendJunk(s, seats[3 - s.Id], k * 5);
        }

        if (card.IsChaos)
        {
            ChaosPlayed[card.Chaos] = ChaosPlayed.GetValueOrDefault(card.Chaos) + 1;
            Chaos(card.Chaos, s, pile);
        }

        var g = GearOf(Plays);
        if (mode != OverspeedMode.Rush && g > Gear) Shift(g);
        return true;
    }

    public static int GearOf(int plays) => plays >= GearAt[4] ? 4 : plays >= GearAt[3] ? 3 : plays >= GearAt[2] ? 2 : 1;

    private void Shift(int g)
    {
        Gear = g;
        gearShiftAt = step;
        BannerAll(g == 4 ? "OVERSPEED" : "GEAR " + g, GearColors[g]);
        Sfx.Play(Sfx.Rev, 0.9f);
        if (g == 4) Sfx.Play(Sfx.Warning, 0.6f);
        while (piles.Count < PileCount[g]) AddPile();
        Layout();
        foreach (var s in ActiveSeats()) s.Stock.Insert(Math.Min(1, s.Stock.Count), RandomChaos());
    }

    private void Fumble(Seat s)
    {
        s.LockUntil = step + FumbleSteps;
        s.FumbleAt = step;
        s.Chain = 0;
        s.Fumbles++;
        Sfx.Play(Sfx.Error, 0.6f);
    }

    internal void Dump(Seat s)
    {
        var c = s.Hand[s.Cursor];
        if (c == null) return;
        if (c.Value.IsJunk)
        {
            particles.Shatter((int)SlotScreenX(s, s.Cursor), (int)SlotScreenY(s, s.Cursor), 9, 13, SpeedArt.JunkFace);
            Sfx.Play(Sfx.Break, 0.6f);
            s.LockUntil = step + JunkDumpSteps;
        }
        else
        {
            s.Stock.Add(c.Value);
            Sfx.Play(Sfx.Swish, 0.5f);
            s.LockUntil = step + DumpSteps;
        }
        s.Hand[s.Cursor] = null;
        s.RefillAt[s.Cursor] = s.LockUntil;
    }

    private void SendJunk(Seat from, Seat to, int delay)
    {
        from.JunkSent++;
        flights.Add(new Flight
        {
            Card = SpeedCard.Junk, X0 = SlotScreenX(from, 2), Y0 = SlotScreenY(from, 2), Victim = to.Id, Owner = from.Id,
            At = step + delay, Steps = JunkFlightSteps,
        });
    }

    /// <summary>Junk lands: in an empty slot, else over a card (which goes to the bottom of the stock).</summary>
    private void TakeJunk(Seat s)
    {
        if (s.Hand.Count(c => c is { IsJunk: true }) >= 3)
        {
            s.Stock.Insert(0, SpeedCard.Junk);
            return;
        }
        var empty = Array.FindIndex(s.Hand, c => c == null);
        if (empty >= 0)
        {
            s.Hand[empty] = SpeedCard.Junk;
            return;
        }
        var real = Enumerable.Range(0, HandSize).Where(i => s.Hand[i] is { IsJunk: false }).ToList();
        var slot = real[random.Next(real.Count)];
        s.Stock.Add(s.Hand[slot]!.Value);
        s.Hand[slot] = SpeedCard.Junk;
    }

    private void Chaos(ChaosKind kind, Seat s, Pile pile)
    {
        var o = seats[3 - s.Id];
        var (_, color) = SpeedArt.ChaosArt[kind];
        rings.Add(new Ring(PileX(pile) + 4.5f, PileY + 6, 1.8f, 40) { Color = color, AltColor = ColorFx.Dim(color, 0.4f) });
        if (mode == OverspeedMode.Rush)
        {
            // Alone, every chaos card is a WILD that also clears a junk card from your hand.
            BannerAll("WILD", Color.White);
            foreach (var p in piles) p.WildUntil = step + WildSteps;
            var j = Array.FindIndex(s.Hand, c => c is { IsJunk: true });
            if (j >= 0) { s.Hand[j] = null; s.RefillAt[j] = step + RefillSteps; }
            Sfx.Play(Sfx.PowerUp, 0.6f);
            return;
        }
        BannerAll(kind.ToString().ToUpperInvariant(), kind == ChaosKind.Wild ? Color.White : color);
        switch (kind)
        {
            case ChaosKind.Bomb:
                Reflip(null);
                o.Chain = 0;
                SendJunk(s, o, 6);
                shake.Start(18, 2);
                flash.Start(4, Color.FromArgb(70, 30, 0));
                Sfx.Play(Sfx.Explosion, 0.8f);
                break;
            case ChaosKind.Freeze:
                o.FrozenUntil = step + FreezeSteps;
                Sfx.Play(Sfx.Freeze);
                break;
            case ChaosKind.Wild:
                foreach (var p in piles) p.WildUntil = step + WildSteps;
                Sfx.Play(Sfx.PowerUp, 0.6f);
                break;
            case ChaosKind.Flip:
                o.FlippedUntil = step + FlipSteps;
                Sfx.Play(Sfx.Teleport, 0.7f);
                break;
        }
    }

    /// <summary>Every pile turns up a fresh card; cards still in the air vanish in sparks.</summary>
    private void Reflip(string? why)
    {
        Reflips++;
        foreach (var f in flights.Where(f => f.Pile != null && !f.Done))
        {
            f.Done = true;
            particles.Burst(f.X0 + 4, f.Y0 + 6, 6, 6, PlayerColors[f.Owner], 4);
        }
        foreach (var p in piles)
        {
            p.Top = p.Shown = SpeedCard.Of(DrawReserve());
            p.WildUntil = 0;
            p.FlipAt = step;
        }
        stuckSteps = 0;
        Sfx.Play(Sfx.Whoosh, 0.6f);
        if (why != null) BannerAll(why, Color.FromArgb(230, 230, 230));
    }

    // ---------- Banners ----------

    private void BannerAll(string text, Color color, int life = 66) => banners.Add(new Banner(text, color, step, 0, life));
    private void BannerFor(int seat, string text, Color color) => banners.Add(new Banner(text, color, step, seat));

    // ---------- Geometry ----------

    /// <summary>A hand slot's left edge, in the seat's own coordinates.</summary>
    internal static int SlotX(int slot) => 2 + slot * 11;
    internal int SlotY(Seat s, int slot) => s.Cursor == slot && InPlay ? 49 : 50;

    /// <summary>A hand slot's top-left on the real screen.</summary>
    internal float SlotScreenX(Seat s, int slot) => s.Id == 1 ? SlotX(slot) : 63 - (SlotX(slot) + SpeedArt.Width - 1);
    internal float SlotScreenY(Seat s, int slot) => s.Id == 1 ? SlotY(s, slot) : 63 - (SlotY(s, slot) + SpeedArt.Height - 1);

    internal int StepNow => step;
}
