using System.Diagnostics;
using Core;
using Core.Display;
using Core.Effects;
using Core.Inputs;
using Core.Scores;
using Core.Sounds;

namespace DeadMansDice;

public enum DicePhase { Title, Roll, Turn, Said, Accuse, Reveal, Settled, Ending }

/// <summary>
/// Liar's dice by candlelight on a ghost ship: you against the Accountant, the Sailor and the Widow.
/// The rules are in <see cref="DiceTable"/>, the characters' play in <see cref="DiceAi"/>.
///
/// The title picks EASY or HARD with the stick. On your turn the stick builds a bid (left/right the
/// face, up/down how many), Green places it, Red calls the standing bid a lie, and Blue shows or
/// hides the odds of the standing bid and of yours. Holding Green on anyone else's turn hurries
/// them. Yellow is the cabinet's pause.
///
/// Each character has a tell just before a bid: the Accountant's glasses flash, the Sailor shakes,
/// the Widow's eyes close. The Widow also remembers lies you were caught in. The cabinet is shared,
/// so that memory fades by half each new game rather than following the next player for ever.
///
/// Hidden dice can't stay hidden on a screen two players share, so this is for one player.
/// Runs in fixed 30-per-second steps timed by a clock, like Runback.
/// </summary>
public partial class DeadMansDiceGame : IPlayableGameElement, IOwnButtonLights, IClockTimed
{
    public const int StepsPerSecond = 30;
    private const double StepMs = 1000.0 / StepsPerSecond;
    private const float Dt = 1f / StepsPerSecond;
    private const float Hurry = 3.5f;

    private const float CupDownAt = 0.95f, RollEnds = 1.6f, SaidFor = 1.35f, YourBidFor = 0.5f, AccuseFor = 1.5f;
    private const float FirstMatchAt = 0.7f, MatchEvery = 0.24f, SettledFor = 2.6f, EndingFor = 5f;
    private const float PressGuard = 0.3f;       // A Green meant to hurry someone can't place your bid.
    private const int RepeatDelay = 10, RepeatEvery = 4;
    private const int MaxLies = 12;

    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly DiceAi ai;
    private readonly LitCanvas canvas = new() { BloomStrength = 0.4f, BloomThreshold = 0.7f };
    private readonly Fireworks fireworks;
    private readonly ScreenShake shake = new();

    private double lastMs = double.NaN, accumulatedMs;
    private int step;
    private float time, phaseTime, thinkFor;
    private bool cupLanded, hurrying;
    private Choice? plan;
    private string line = "";
    private int lineBy;
    private int told;
    private readonly List<(int Seat, int Index)> matches = new();

    private JoystickDirection heldStick;
    private int heldSteps;
    private JoystickDirection stick;
    private bool greenWas = true, redWas = true, blueWas = true, greenPress, redPress, bluePress;
    private (bool, bool, bool)? lightsShown;
    private int lightsWrittenAt = int.MinValue / 2;

    public DeadMansDiceGame(Func<double>? clockMs = null, Random? random = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        ai = new DiceAi(new Random(this.random.Next()));
        fireworks = new Fireworks(64, 44, new Random(this.random.Next()), 0.7f);
        Table = new DiceTable(this.random);
        LiesKnown = LoadLies();
    }

    public GameOverState State { get; private set; } = GameOverState.None;

    // Read-only views, for tests and tools.
    public DiceTable Table { get; private set; }
    public DicePhase Phase { get; private set; }
    public DiceLevel Level { get; private set; }
    public int SelCount { get; private set; }
    public int SelFace { get; private set; }
    public bool ShowOdds { get; private set; }
    public int LiesKnown { get; private set; }
    public bool Won { get; private set; }
    public int Place { get; private set; }
    public Verdict? Result { get; private set; }
    public float PhaseTime => phaseTime;
    public bool YourTurn => Phase == DicePhase.Turn && Table.Turn == 0;
    public bool CanBid => YourTurn && Table.CanRaise;
    public bool CanCall => YourTurn && Table.Standing != null;
    public double MeanLevel => canvas.MeanLevel();

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console)
    {
        stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        Edge(buttons.IsGreenPushed(), ref greenWas, ref greenPress);
        Edge(buttons.IsRedPushed(), ref redWas, ref redPress);
        Edge(buttons.IsBluePushed(), ref blueWas, ref bluePress);

        var ready = phaseTime > PressGuard;
        var lights = Phase == DicePhase.Title ? (false, true, false) : (CanCall && ready, CanBid && ready, YourTurn);
        if (lights == lightsShown && step - lightsWrittenAt < StepsPerSecond / 2) return;
        console.LightButtons(red: lights.Item1, green: lights.Item2, blue: lights.Item3, yellow: false);
        lightsShown = lights;
        lightsWrittenAt = step;
    }

    private static void Edge(bool now, ref bool was, ref bool press)
    {
        if (now && !was) press = true;
        was = now;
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
        for (var i = 0; i < Math.Min(steps, 3); i++) Step();
    }

    private void Step()
    {
        if (State != GameOverState.None) return;
        step++;
        time += Dt;
        hurrying = greenWas && Phase is not (DicePhase.Title or DicePhase.Ending) && !YourTurn;
        phaseTime += hurrying ? Dt * Hurry : Dt;
        shake.Update();
        fireworks.Update();
        fireworks.Update();

        switch (Phase)
        {
            case DicePhase.Title: TitleStep(); break;
            case DicePhase.Roll: RollStep(); break;
            case DicePhase.Turn when Table.Turn == 0: YourStep(); break;
            case DicePhase.Turn: TheirStep(); break;
            case DicePhase.Said:
                if (phaseTime > (line == "" ? YourBidFor : SaidFor)) StartTurn();
                break;
            case DicePhase.Accuse:
                if (phaseTime > AccuseFor)
                {
                    Go(DicePhase.Reveal);
                    Sfx.Play(Sfx.Swish);
                }
                break;
            case DicePhase.Reveal: RevealStep(); break;
            case DicePhase.Settled:
                if (phaseTime > SettledFor) AfterRound();
                break;
            case DicePhase.Ending:
                if (phaseTime > EndingFor || phaseTime > 1.5f && greenPress)
                    State = Won ? GameOverState.Player1Wins : GameOverState.Player2Wins;
                break;
        }
        greenPress = redPress = bluePress = false;
    }

    private void Go(DicePhase phase)
    {
        Phase = phase;
        phaseTime = 0;
    }

    /// <summary>The stick's push this step: once when it moves, then repeating for up and down.</summary>
    private JoystickDirection Nudge(bool repeat)
    {
        if (stick != heldStick)
        {
            heldStick = stick;
            heldSteps = 0;
            return stick;
        }
        if (!repeat || !(stick.IsUp() || stick.IsDown())) return JoystickDirection.None;
        return ++heldSteps >= RepeatDelay && (heldSteps - RepeatDelay) % RepeatEvery == 0 ? stick : JoystickDirection.None;
    }

    private void TitleStep()
    {
        if (Nudge(false) != JoystickDirection.None)
        {
            Level = Level == DiceLevel.Easy ? DiceLevel.Hard : DiceLevel.Easy;
            Sfx.Play(Sfx.Tick, pitch: Level == DiceLevel.Hard ? 0.8f : 1.1f);
        }
        if (!greenPress || phaseTime < PressGuard) return;
        Sfx.Play(Sfx.Select);
        LiesKnown /= 2;
        SaveLies();
        StartRound();
    }

    private void StartRound()
    {
        Result = null;
        line = "";
        cupLanded = false;
        Go(DicePhase.Roll);
        Sfx.Play(DiceSounds.Rattle);
    }

    private void RollStep()
    {
        if (phaseTime > CupDownAt && !cupLanded)
        {
            cupLanded = true;
            shake.Start(5, 1);
            Sfx.Play(DiceSounds.CupDown);
        }
        if (phaseTime > RollEnds) StartTurn();
    }

    private void StartTurn()
    {
        Go(DicePhase.Turn);
        line = "";
        plan = null;
        if (Table.Turn != 0)
        {
            plan = ai.Decide(Table, Table.Turn, Level, LiesKnown);
            thinkFor = 1 + (float)random.NextDouble() * 0.7f;
            return;
        }
        // Start from the cheapest raise of the face on the table, or an ordinary opening.
        if (Table.Standing is { } bid)
        {
            SelFace = Table.MinCount(bid.Face) <= Table.InPlay ? bid.Face : 6;
            SelCount = Table.MinCount(SelFace);
        }
        else
        {
            SelFace = 2;
            SelCount = Math.Max(1, (int)Math.Round(Table.InPlay / 4.0));
        }
        heldStick = stick;
        Sfx.Play(Sfx.Beat, 0.6f);
    }

    private void YourStep()
    {
        var nudge = Nudge(true);
        if (Table.CanRaise && nudge != JoystickDirection.None) Adjust(nudge);
        if (bluePress)
        {
            ShowOdds = !ShowOdds;
            Sfx.Play(Sfx.Click);
        }
        if (phaseTime < PressGuard) return;
        if (redPress)
        {
            if (CanCall) Accuse();
            else Sfx.Play(Sfx.Error, 0.6f);
        }
        else if (greenPress)
        {
            if (!CanBid)
            {
                Sfx.Play(Sfx.Error, 0.6f);
                return;
            }
            Table.Place(SelCount, SelFace);
            line = "";
            shake.Start(3, 1);
            Sfx.Play(Sfx.Place);
            Go(DicePhase.Said);
        }
    }

    private void Adjust(JoystickDirection nudge)
    {
        var (count, face) = (SelCount, SelFace);
        // One axis at a time: a diagonal on the stick counts as left or right.
        var turn = (nudge.IsRight() ? 1 : 0) - (nudge.IsLeft() ? 1 : 0);
        if (turn != 0)
        {
            do face = (face - 2 + turn + 5) % 5 + 2;
            while (Table.MinCount(face) > Table.InPlay);
            count = Math.Max(count, Table.MinCount(face));
        }
        else count = Math.Clamp(count + (nudge.IsUp() ? 1 : -1), Table.MinCount(face), Table.InPlay);

        if ((count, face) == (SelCount, SelFace)) return;
        Sfx.Play(Sfx.Tick, pitch: 0.8f + count * 0.04f);
        (SelCount, SelFace) = (count, face);
    }

    private void TheirStep()
    {
        if (phaseTime < thinkFor) return;
        if (plan!.Call)
        {
            Accuse();
            return;
        }
        var seat = Table.Turn;
        Table.Place(plan.Count, plan.Face);
        Say(seat, Talk.Bid);
        if (seat == DiceAi.Widow && LiesKnown > 1 && random.NextDouble() < 0.22) line = $"YOU LIED {LiesKnown} X.";
        shake.Start(2, 1);
        Sfx.Play(Sfx.Place, 0.8f, 1.1f - seat * 0.12f);
        Go(DicePhase.Said);
    }

    private void Say(int seat, Talk talk)
    {
        var options = Lines.For(seat, talk);
        line = options[random.Next(options.Length)];
        lineBy = seat;
    }

    private void Accuse()
    {
        Result = Table.Call();
        if (Result.Caller == 0) (line, lineBy) = ("LIAR!", 0);
        else Say(Result.Caller, Talk.Accuse);
        matches.Clear();
        told = 0;
        foreach (var seat in RevealOrder)
            for (var i = 0; i < Table.Dice(seat).Count; i++)
                if (DiceTable.Matches(Table.Dice(seat)[i], Table.Standing!.Face)) matches.Add((seat, i));
        shake.Start(8, 1);
        Sfx.Play(DiceSounds.Accuse);
        Go(DicePhase.Accuse);
    }

    private void RevealStep()
    {
        var now = Math.Clamp((int)((phaseTime - FirstMatchAt) / MatchEvery), 0, matches.Count);
        if (phaseTime >= FirstMatchAt && now > told)
        {
            told = now;
            Sfx.Play(DiceSounds.Found, pitch: MathF.Pow(2, told / 12f));
        }
        if (phaseTime < FirstMatchAt + 0.5f + matches.Count * MatchEvery) return;

        told = matches.Count;
        Table.Settle(Result!);
        if (Result!.Loser == 0 && !Result.Holds)
        {
            LiesKnown = Math.Min(MaxLies, LiesKnown + 1);
            SaveLies();
        }
        Sfx.Play(Result.Loser == 0 ? Sfx.PowerDown : Sfx.Match);
        shake.Start(5, 1);
        Go(DicePhase.Settled);
    }

    private void AfterRound()
    {
        if (Table.Left(0) == 0 || Table.Alive == 1)
        {
            Won = Table.Left(0) > 0;
            Place = Won ? 1 : Table.Alive + 1;
            if (Won) fireworks.Celebrate(9, 200);
            Go(DicePhase.Ending);
            return;
        }
        Table.NewRound(Result!.Loser);
        StartRound();
    }

    // ---------- The Widow's memory ----------

    private static string LiesFile => Path.Combine(Path.GetDirectoryName(HighScoreTable.Directory)!, "dead-mans-dice-lies.txt");

    private static int LoadLies()
    {
        try
        {
            return File.Exists(LiesFile) && int.TryParse(File.ReadAllText(LiesFile), out var n) ? Math.Clamp(n, 0, MaxLies) : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private void SaveLies()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LiesFile)!);
            File.WriteAllText(LiesFile, LiesKnown.ToString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"Dead Man's Dice couldn't save the Widow's memory: {ex.Message}");
        }
    }
}
