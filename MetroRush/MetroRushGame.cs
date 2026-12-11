using System.Diagnostics;
using Core;
using Core.Effects;
using Core.Scores;
using Core.Sounds;

namespace MetroRush;

public sealed partial class MetroRushGame : IPlayableGameElement, IHighScoreGame, IDisposable, IClockTimed
{
    private enum Phase { Ready, Running, Result }
    private const int JumpTicks = 44, SlideTicks = 42;
    private readonly Func<double> clockMs;
    private readonly Particles sparks = new(0.075f, 42);
    private readonly MetroAudio? audio;
    private readonly HighScoreTable table;
    private readonly bool[] collected = new bool[Course.Marks.Length];
    private Phase phase;
    private int tick, cursor, targetLane, jump, slide, stumble, coinFlash, nearFlash, resultTicks;
    private int lastLane, lastMove = -100, bonus, best;
    private float lane;
    private double lastMs, remainder;
    private JoystickDirection held;
    private bool hadGreen;

    public MetroRushGame() : this(true) { }
    internal MetroRushGame(bool sound, Func<double>? clockMs = null)
    {
        var clock = Stopwatch.StartNew();
        this.clockMs = clockMs ?? (() => clock.Elapsed.TotalMilliseconds);
        table = HighScoreTable.Load(HighScoreKey);
        best = table.Entries.FirstOrDefault()?.Score ?? 0;
        if (sound) audio = MetroAudio.Open();
    }

    public string HighScoreKey => "metro-rush-1p";
    public string HighScoreTitle => "METRO RUSH";
    public int FinalScore => Math.Max(0, tick / 6 + bonus);
    public GameOverState State { get; private set; }

    public void HandleInput(IPlayerConsole console)
    {
        var stick = console.ReadJoystick();
        var pressed = stick & ~held;
        held = stick;
        bool green = console.ReadButtons().IsGreenPushed();
        bool start = green && !hadGreen;
        hadGreen = green;
        if (phase != Phase.Running)
        {
            if (start)
            {
                // Quick replay still banks the finished score. Waiting uses the cabinet initials screen.
                if (phase == Phase.Result && table.Qualifies(FinalScore)) table.Add("P1", FinalScore);
                Start();
            }
            return;
        }
        if (pressed.IsLeft() || pressed.IsRight())
        {
            int next = Math.Clamp(targetLane + (pressed.IsRight() ? 1 : -1), -1, 1);
            if (next != targetLane)
            {
                lastLane = targetLane;
                lastMove = tick;
                targetLane = next;
                Sfx.PlayVaried(Sfx.Swish, 0.6f);
            }
        }
        if (pressed.IsUp() && jump == 0 && slide == 0)
        {
            jump = JumpTicks;
            Sfx.Play(Sfx.Jump);
        }
        if (pressed.IsDown() && slide == 0)
        {
            jump = 0;
            slide = SlideTicks;
            Sfx.Play(Sfx.Skid, 0.6f, 1.3f);
        }
    }

    private void Start()
    {
        phase = Phase.Running;
        tick = cursor = targetLane = jump = slide = stumble = bonus = nearFlash = coinFlash = resultTicks = 0;
        lane = 0;
        lastMove = -100;
        Array.Clear(collected);
        sparks.Clear();
        lastMs = clockMs();
        remainder = 0;
    }

    public void Update()
    {
        double now = clockMs();
        double elapsed = now - lastMs;
        lastMs = now;
        // The cabinet stops calling Update while its pause menu is open.
        if (elapsed > 350 || phase == Phase.Ready) return;
        remainder += elapsed * 60 / 1000;
        while (remainder >= 1)
        {
            Step();
            remainder--;
        }
    }

    private void Step()
    {
        if (phase == Phase.Result)
        {
            if (++resultTicks >= 300) State = GameOverState.ScoreComplete;
            return;
        }
        if (phase != Phase.Running) return;
        tick++;
        sparks.Update();
        lane += Math.Clamp(targetLane - lane, -0.15f, 0.15f);
        if (jump > 0 && --jump == 0)
        {
            sparks.Burst(PlayerX - 2, 54, 4, 0, Dust, 4);
            Sfx.Play(Sfx.Land, 0.8f);
        }
        if (slide > 0) slide--;
        if (stumble > 0) stumble--;
        if (nearFlash > 0) nearFlash--;
        if (coinFlash > 0) coinFlash--;
        while (cursor < Course.Marks.Length && Course.Marks[cursor].Tick <= tick)
        {
            Resolve(Course.Marks[cursor], cursor);
            cursor++;
        }
        if (tick == Course.Duration)
        {
            phase = Phase.Result;
            Sfx.Play(Sfx.LevelUp);
            best = Math.Max(best, FinalScore);
        }
    }

    private float Lift => 10f * MathF.Sin(MathF.PI * jump / JumpTicks);
    private int PlayerX => (int)MathF.Round(32 + lane * 20);

    private void Resolve(Mark mark, int index)
    {
        float separation = Math.Abs(lane - mark.Lane);
        if (stumble > 0) return;
        if (mark.Token != Token.None)
        {
            if (separation > 0.46f || (mark.Token == Token.High && Lift < 3) ||
                (mark.Token == Token.Duck && slide == 0)) return;
            collected[index] = true;
            bonus += mark.Token == Token.Low ? 15 : 25;
            coinFlash = 7;
            Sfx.PlayVaried(Sfx.Coin, 0.8f);
            sparks.Burst(PlayerX - 1, 49 - Lift, 2, 0, Gold, 3);
            return;
        }
        if (separation < 0.55f)
        {
            if (mark.Obstacle == Obstacle.Barrier && Lift >= 4) return;
            if (mark.Obstacle == Obstacle.Gate && slide > 0) return;
            bonus = Math.Max(-tick / 6, bonus - 75);
            stumble = 42;
            Sfx.Play(Sfx.Crash, 0.7f);
            sparks.Burst(PlayerX - 3, 51, 6, 3, Coral, 12);
        }
        else if (mark.Obstacle == Obstacle.Train && mark.Lane == lastLane && tick - lastMove <= 14)
        {
            bonus += 40;
            nearFlash = 24;
            Sfx.Play(Sfx.Bonus, 0.7f);
            int side = Math.Sign(mark.Lane - lane);
            for (int i = 0; i < 3; i++)
                sparks.Add(PlayerX + 2 * side, 54, side * (0.4f + i * 0.25f), -0.7f, Gold, 12);
            audio?.Pass(side);
        }
    }

    public void Dispose() => audio?.Dispose();
}
