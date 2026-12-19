using System.Diagnostics;
using Core;
using Core.Scores;
using Core.Sounds;
using Turnover.Bits;

namespace Turnover;

public enum TurnoverPhase
{
    Pick,       // 1P: kitchen and room.
    Intro,      // The room's card (race: the round, then 3-2-1).
    Play,
    Clear,      // Stars, then Green for the next room or Blue to try it again.
    RoundOver,  // Race: who took it.
    Over,       // The last card, then the game reports its result.
}

/// <summary>
/// Turnover: an original rotate-the-room puzzle platformer. A tiny night baker gathers every sweet from a tin
/// built of braced steel by spinning the whole tin a quarter turn at a time; the baker and the sugar cubes fall
/// to whatever is the floor now.
///
///   Stick left/right: walk, and push a cube. Red: hop (with the stick: one or two cells across).
///   Green: turn clockwise. Blue: turn the other way. Stick down: take back a move; hold to rewind.
///   Yellow: the arcade's pause.
///
/// 1P: three kitchens of eight rooms. Three stars a room, kept once earned: clear it, clear it within par turns,
/// clear it with the gold cherry. Twelve stars in a kitchen open the next one.
/// RACE: the same room for both seats, each on their own half facing them. First to three rooms.
///
/// Moves by a clock, in fixed steps of 1/60 s.
/// </summary>
public sealed partial class TurnoverGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int StepsPerSecond = 60;
    private const double StepMs = 1000.0 / StepsPerSecond;
    public const int StarsToOpen = 12;
    public const int RaceTarget = 3;
    public const int RaceRounds = 7;
    public const int RaceSeconds = 90;
    public const int ClearedStar = 1, ParStar = 2, CherryStar = 4;

    private const int IntroSteps = 100, RaceIntroSteps = 210, StarsAt = 40, StarEvery = 18, ClearWait = 420;
    private const int RoundOverSteps = 170, OverSteps = 150;

    private readonly bool race;
    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly Seat[] seats = { new(), new() };
    private readonly TinPlay[] tins;
    private readonly int[] stars;
    private readonly int[] wins = new int[2];
    private double lastMs = double.NaN, owedMs;
    private readonly MusicLoop music = new();
    private int step, phaseAt, roomStart, score, gained, pickRoom, round, winner, scoreBefore;
    private int[] raceOrder = Array.Empty<int>();
    private GameOverState result = GameOverState.EndOfGame;

    private sealed class Seat
    {
        public JoystickDirection Stick, StickWas;
        public Buttons Buttons, Was = (Buttons)0xF;
        public Buttons Pressed;
        public (bool, bool, bool)? Lights;
        public int LightsAt;
    }

    /// <param name="race">Two players, a tin each.</param>
    /// <param name="startRoom">1P: skip the picker and start here (for tests).</param>
    public TurnoverGame(bool race = false, int? startRoom = null, Func<double>? clockMs = null, Random? random = null)
    {
        if (clockMs == null)
        {
            var watch = Stopwatch.StartNew();
            clockMs = () => watch.Elapsed.TotalMilliseconds;
        }
        this.race = race;
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        tins = new TinPlay[race ? 2 : 1];
        stars = LoadStars();
        if (race)
        {
            raceOrder = Enumerable.Range(0, Rooms.All.Length).Where(i => Rooms.All[i].Par is >= 2 and <= 4)
                .OrderBy(_ => this.random.Next()).ToArray();
            NextRound();
            return;
        }
        pickRoom = Math.Clamp(startRoom ?? FirstUnfinished(), 0, Rooms.All.Length - 1);
        if (startRoom != null) StartRoom(pickRoom);
        else Enter(TurnoverPhase.Pick);
    }

    public GameOverState State { get; private set; } = GameOverState.None;
    public TurnoverPhase Phase { get; private set; }
    public int PhaseSteps => step - phaseAt;
    public TinPlay Tin(int seat) => tins[seat];
    public int RoomIndex { get; private set; }
    public int PickedRoom => pickRoom;
    public int Round => round;
    public int Wins(int seat) => wins[seat];
    public int StarsFor(int room) => stars[room];
    public int LastStars => gained;
    public int Score => score;
    public int RaceSecondsLeft => Math.Max(0, RaceSeconds - (step - roomStart) / StepsPerSecond);

    public string HighScoreKey => race ? "turnover-race" : "turnover";
    public string HighScoreTitle => "TURNOVER";
    public int FinalScore => race ? 0 : score;

    // ---------- Stars ----------

    private static string StarsFile => Path.Combine(Path.GetDirectoryName(HighScoreTable.Directory)!, "turnover-stars.txt");

    private static int[] LoadStars()
    {
        var s = new int[Rooms.All.Length];
        try
        {
            if (!File.Exists(StarsFile)) return s;
            var text = File.ReadAllText(StarsFile).Trim();
            for (var i = 0; i < Math.Min(text.Length, s.Length); i++) s[i] = Math.Clamp(text[i] - '0', 0, 7);
        }
        catch (Exception e) { Console.WriteLine($"Turnover: couldn't read stars: {e.Message}"); }
        return s;
    }

    private void SaveStars()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StarsFile)!);
            File.WriteAllText(StarsFile, string.Concat(stars.Select(x => (char)('0' + x))));
        }
        catch (Exception e) { Console.WriteLine($"Turnover: couldn't save stars: {e.Message}"); }
    }

    private static int Count(int bits) => System.Numerics.BitOperations.PopCount((uint)bits);

    public int KitchenStars(int kitchen) =>
        Enumerable.Range(kitchen * Rooms.PerKitchen, Rooms.PerKitchen).Sum(i => Count(stars[i]));

    public bool Open(int kitchen) => kitchen == 0 || KitchenStars(kitchen - 1) >= StarsToOpen;

    private int FirstUnfinished()
    {
        for (var i = 0; i < stars.Length; i++)
            if (stars[i] == 0 && Open(i / Rooms.PerKitchen)) return i;
        return 0;
    }

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => Read(0, console);

    public void Handle2PInput(IPlayerConsole console)
    {
        if (race) Read(1, console);
    }

    private void Read(int player, IPlayerConsole console)
    {
        var seat = seats[player];
        var stick = console.ReadJoystick();
        if (player == 1)
        {
            // Player 2 sits across the box, so their stick is turned round.
            var turned = JoystickDirection.None;
            if (stick.IsLeft()) turned |= JoystickDirection.Right;
            if (stick.IsRight()) turned |= JoystickDirection.Left;
            if (stick.IsUp()) turned |= JoystickDirection.Down;
            if (stick.IsDown()) turned |= JoystickDirection.Up;
            stick = turned;
        }
        seat.Stick = stick;
        seat.Buttons = console.ReadButtons();
        seat.Pressed |= seat.Buttons & ~seat.Was;
        seat.Was = seat.Buttons;

        var lights = Lights(player);
        if (lights == seat.Lights && step - seat.LightsAt < StepsPerSecond / 2) return;
        console.LightButtons(lights.Red, lights.Green, lights.Blue, false);
        seat.Lights = lights;
        seat.LightsAt = step;
    }

    private (bool Red, bool Green, bool Blue) Lights(int player) => Phase switch
    {
        TurnoverPhase.Pick => (false, true, false),
        TurnoverPhase.Clear => (false, PhaseSteps > StarsAt, PhaseSteps > StarsAt),
        TurnoverPhase.Play when tins[player].Beat is not (Beat.Turn or Beat.Dead or Beat.Done) => (true, true, true),
        _ => (false, false, false),
    };

    // ---------- Steps ----------

    public void Update()
    {
        var now = clockMs();
        if (double.IsNaN(lastMs)) lastMs = now - StepMs;
        owedMs += Math.Min(200, now - lastMs);
        lastMs = now;
        while (owedMs >= StepMs - .01 && State == GameOverState.None)
        {
            owedMs -= StepMs;
            Step();
        }
        PlayMusic();
    }

    /// <summary>The kitchen's tune, soft in the picker and on the cards; silent once the run is over.</summary>
    private void PlayMusic()
    {
        if (State != GameOverState.None || Phase == TurnoverPhase.Over) return;
        var kitchen = race ? round % TurnoverMusic.Kitchens.Length : (Phase == TurnoverPhase.Pick ? pickRoom : RoomIndex) / Rooms.PerKitchen;
        var tense = race && Phase == TurnoverPhase.Play && (RaceSecondsLeft <= 30 || wins.Max() == RaceTarget - 1);
        music.Play(TurnoverMusic.Kitchens[kitchen], tense ? 1 : 0, Phase == TurnoverPhase.Play ? 0.5f : 0.35f);
    }

    private void Step()
    {
        step++;
        UpdateEffects();
        switch (Phase)
        {
            case TurnoverPhase.Pick:
                PickStep();
                break;
            case TurnoverPhase.Intro:
                if (race && PhaseSteps is (30 or 90 or 150)) Sfx.Play(Sfx.Beat);
                if (PhaseSteps >= (race ? RaceIntroSteps : IntroSteps) || !race && PhaseSteps > 12 && Pressed(0, Buttons.Green | Buttons.Red))
                {
                    if (race) Sfx.Play(Sfx.Go);
                    roomStart = step;
                    Enter(TurnoverPhase.Play);
                }
                break;
            case TurnoverPhase.Play:
                PlayStep();
                break;
            case TurnoverPhase.Clear:
                ClearStep();
                break;
            case TurnoverPhase.RoundOver:
                if (PhaseSteps >= RoundOverSteps) AfterRound();
                break;
            case TurnoverPhase.Over:
                if (PhaseSteps >= OverSteps) State = result;
                break;
        }
        foreach (var s in seats)
        {
            s.Pressed = Buttons.None;
            s.StickWas = s.Stick;
        }
    }

    private bool Pressed(int player, Buttons any) => (seats[player].Pressed & any) != 0;

    private void Enter(TurnoverPhase phase)
    {
        Phase = phase;
        phaseAt = step;
        foreach (var s in seats) s.Pressed = Buttons.None;
    }

    private void PickStep()
    {
        var s = seats[0];
        bool Tap(Func<JoystickDirection, bool> way) => way(s.Stick) && !way(s.StickWas);
        var to = pickRoom;
        if (Tap(JoystickDirectionExtensions.IsLeft)) to--;
        else if (Tap(JoystickDirectionExtensions.IsRight)) to++;
        else if (Tap(JoystickDirectionExtensions.IsUp)) to -= 4;
        else if (Tap(JoystickDirectionExtensions.IsDown)) to += 4;
        to = Math.Clamp(to, 0, Rooms.All.Length - 1);
        if (to != pickRoom)
        {
            Sfx.Play(to / Rooms.PerKitchen != pickRoom / Rooms.PerKitchen ? Sfx.Swish : Sfx.Tick);
            pickRoom = to;
        }
        if (PhaseSteps < 10 || !Pressed(0, Buttons.Green | Buttons.Red)) return;
        if (!Open(pickRoom / Rooms.PerKitchen)) { Sfx.Play(Sfx.Error); return; }
        Sfx.Play(Sfx.Select);
        StartRoom(pickRoom);
    }

    private void StartRoom(int index)
    {
        RoomIndex = index;
        tins[0] = new TinPlay(Rooms.All[index]);
        ClearEffects();
        Enter(TurnoverPhase.Intro);
    }

    private TinInput Ask(int player)
    {
        var s = seats[player];
        return new TinInput
        {
            Stick = s.Stick.IsLeft() ? -1 : s.Stick.IsRight() ? 1 : 0,
            Back = s.Stick.IsDown(),
            Hop = Pressed(player, Buttons.Red),
            Cw = Pressed(player, Buttons.Green),
            Ccw = Pressed(player, Buttons.Blue),
        };
    }

    private void PlayStep()
    {
        for (var i = 0; i < tins.Length; i++)
        {
            tins[i].Step(StepMs, Ask(i));
            foreach (var e in tins[i].Events) React(i, e);
            tins[i].Events.Clear();
        }
        if (race) RaceStep();
        else if (tins[0].Beat == Beat.Done) RoomCleared();
    }

    private void RoomCleared()
    {
        var tin = tins[0];
        gained = ClearedStar | (tin.Now.Turns <= tin.Room.Par ? ParStar : 0) | (tin.Now.Cherry ? CherryStar : 0);
        var seconds = (step - roomStart) / StepsPerSecond;
        score += 100 * tin.Room.Par + 200 + ((gained & ParStar) != 0 ? 500 : 0) + ((gained & CherryStar) != 0 ? 300 : 0) +
                 Math.Max(0, 60 - seconds) * 5;
        stars[RoomIndex] |= gained;
        SaveStars();
        Enter(TurnoverPhase.Clear);
    }

    private void ClearStep()
    {
        var shown = (PhaseSteps - StarsAt) / StarEvery;
        if ((PhaseSteps - StarsAt) % StarEvery == 0 && shown is >= 0 and < 3 && (gained >> shown & 1) != 0)
            Sfx.Play(Sfx.Score, 1, 1 + shown * .19f);
        if (PhaseSteps < StarsAt) return;
        if (Pressed(0, Buttons.Blue))
        {
            // The score counts a room once: trying again gives back what this go earned.
            score = scoreBefore;
            Sfx.Play(Sfx.Back);
            StartRoom(RoomIndex);
            return;
        }
        if (PhaseSteps < ClearWait && !Pressed(0, Buttons.Green | Buttons.Red)) return;
        scoreBefore = score;
        if (RoomIndex % Rooms.PerKitchen < Rooms.PerKitchen - 1)
        {
            StartRoom(RoomIndex + 1);
            return;
        }
        result = GameOverState.Player1Wins;
        Sfx.Play(Sfx.BigClear);
        Enter(TurnoverPhase.Over);
    }



    // ---------- The race ----------

    private void NextRound()
    {
        RoomIndex = raceOrder[round++ % raceOrder.Length];
        tins[0] = new TinPlay(Rooms.All[RoomIndex]);
        tins[1] = new TinPlay(Rooms.All[RoomIndex]);
        ClearEffects();
        Enter(TurnoverPhase.Intro);
    }

    private void RaceStep()
    {
        bool a = tins[0].Beat == Beat.Done, b = tins[1].Beat == Beat.Done;
        if (!a && !b && step - roomStart < RaceSeconds * StepsPerSecond) return;
        // Out of time: whoever has eaten more takes it. Level, or both on the same step: nobody does.
        int left = tins[0].Now.SweetsLeft, right = tins[1].Now.SweetsLeft;
        winner = a != b ? (a ? 0 : 1) : left == right ? -1 : left < right ? 0 : 1;
        if (winner >= 0) wins[winner]++;
        Sfx.Play(winner >= 0 ? Sfx.BigClear : Sfx.Miss);
        Enter(TurnoverPhase.RoundOver);
    }

    private void AfterRound()
    {
        if (wins.Max() < RaceTarget && round < RaceRounds) { NextRound(); return; }
        State = wins[0] == wins[1] ? GameOverState.Draw : wins[0] > wins[1] ? GameOverState.Player1Wins : GameOverState.Player2Wins;
    }
}
