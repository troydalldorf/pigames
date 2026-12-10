using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Effects;
using Core.Scores;

namespace DragonEgg;

public sealed partial class DragonEggGame : IDuoPlayableGameElement, IOwnButtonLights, IHighScoreGame
{
    private const double StepMs = 1000.0 / 30;
    private const int BurstAt = 18, SneezeAt = 34;
    private static readonly Color Gold = Color.FromArgb(255, 178, 53);
    private readonly bool coop;
    private readonly Func<double> clock;
    private double lastMs, remainder;
    private int tick, serveSeat, serveNumber, saver, hatchTick, hatches, cracks;
    private bool serving = true, saved;
    private readonly End[] ends = { new(), new() };
    private readonly List<Ball> balls = new(2);
    private readonly Crystal[] crystals =
    {
        new(15, 30, Color.FromArgb(58, 221, 204)),
        new(48, 33, Color.FromArgb(244, 99, 159)),
        new(32, 21, Color.FromArgb(169, 121, 255))
    };
    private readonly Particles particles = new(gravity: 0.035f, maxParticles: 80);
    private readonly ScreenShake shake = new();
    private Ring? wave;

    private sealed class End
    {
        public bool Held, Pending, Firing;
        public float Lift;
        public bool? Lamp;
    }

    private sealed class Crystal
    {
        public Crystal(int x, int y, Color color) => (X, Y, Color) = (x, y, color);
        public readonly int X, Y;
        public readonly Color Color;
        public bool Lit;
    }

    internal sealed class Ball
    {
        public float X, Y, Vx, Vy;
        // When riding a flipper, X and Y follow its surface. Travel runs from hinge to tip.
        public int Seat = -1, Hand = 1;
        public float Travel;
        public int Comet;
        public readonly Trail Trail = new(5);
        public Ball(float x, float y, float vx, float vy) => (X, Y, Vx, Vy) = (x, y, vx, vy);
    }

    public DragonEggGame(bool coop = false, Func<double>? clockMs = null)
    {
        this.coop = coop;
        clock = clockMs ?? (() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency);
        lastMs = clock();
    }

    public int FinalScore { get; private set; }
    public string HighScoreTitle => coop ? "DRAGON EGG 2P" : "DRAGON EGG 1P";
    public string HighScoreKey => coop ? "dragon-egg-coop" : "dragon-egg-solo";
    public GameOverState State { get; private set; }
    internal int Lives { get; private set; } = 3;
    internal IReadOnlyList<Ball> Balls => balls;
    internal int Hatches => hatches;

    public void HandleInput(IPlayerConsole console) => ReadEnd(console, 0);
    public void Handle2PInput(IPlayerConsole console) => ReadEnd(console, 1);

    private void ReadEnd(IPlayerConsole console, int seat)
    {
        var end = ends[seat];
        var active = seat == 0 || coop;
        var down = active && console.ReadButtons().IsGreenPushed();
        end.Pending |= down && !end.Held;
        end.Held = down;
        var lamp = active && (hatchTick >= BurstAt || (serving ? seat == serveSeat && tick % 30 < 23 :
            balls.Any(b => seat == 0 ? b.Y >= 31.5f : b.Y <= 31.5f)));
        if (end.Lamp != lamp || tick % 60 == 0)
        {
            console.LightButtons(false, lamp, false, false);
            end.Lamp = lamp;
        }
    }

    public void Update()
    {
        var now = clock();
        var elapsed = now - lastMs;
        lastMs = now;
        // Resume a paused game where the players left it.
        remainder += elapsed > 250 ? StepMs : Math.Max(0, elapsed);
        while (remainder + 1e-8 >= StepMs)
        {
            Step();
            remainder -= StepMs;
        }
    }

    private void Step()
    {
        if (State != GameOverState.None) return;
        tick++;
        foreach (var end in ends)
        {
            end.Firing = end.Pending;
            end.Pending = false;
            end.Lift = Math.Clamp(end.Lift + (end.Held || end.Firing ? 0.5f : -0.33f), 0, 1);
        }
        particles.Update();
        shake.Update();
        wave?.Update();

        if (hatchTick > 0)
        {
            AdvanceHatch();
            return;
        }
        if (serving)
        {
            if (ends[serveSeat].Firing)
            {
                var sign = (serveNumber++ % 2 == 0) ? 1 : -1;
                balls.Add(new Ball(sign > 0 ? 18 : 45, FromSeat(48, serveSeat),
                    0.32f * sign, FromVelocity(-2.05f, serveSeat)));
                serving = false;
                saver = saved ? 0 : 90;
                saved = false;
            }
            return;
        }

        if (saver > 0) saver--;
        for (var i = balls.Count - 1; i >= 0; i--)
        {
            var b = balls[i];
            b.Trail.Push(b.X, b.Y);
            if (b.Comet > 0) b.Comet--;
            MoveBall(b);
            if (hatchTick > 0) return;
            if (b.Y >= 5 && b.Y <= 58) continue;
            balls.RemoveAt(i);
            if (balls.Count > 0) continue;
            saved = saver > 0;
            if (!saved && --Lives == 0)
            {
                State = GameOverState.ScoreComplete;
                return;
            }
            serveSeat = coop && b.Y < 5 ? 1 : 0;
            serving = true;
        }
    }

    private void HitCrystal(Crystal c)
    {
        FinalScore += c.Lit ? 5 : 25;
        if (c.Lit || balls.Count > 1) return;
        c.Lit = true;
        var crack = 1 << Array.IndexOf(crystals, c);
        var targetX = 32 + Math.Sign(c.X - 32) * 4;
        var targetY = c.Y < 25 ? 28 : 32;
        particles.Fling(c.X, c.Y, targetX, targetY, c.Color, 6, () => cracks |= crack, spread: 1);
        if (crystals.All(crystal => crystal.Lit))
        {
            hatchTick = 1;
            balls.Clear();
            FinalScore += 100 * ++hatches;
        }
    }

    private void AdvanceHatch()
    {
        hatchTick++;
        if (hatchTick == BurstAt)
        {
            wave = new Ring(32, 32, 1.8f, 39) { Color = Gold, AltColor = Color.Coral };
            shake.Start(5, sidewaysOnly: true);
            for (var i = 0; i < 18; i++)
            {
                var angle = MathF.Tau * i / 18;
                particles.Add(32, 32, 1.4f * MathF.Cos(angle), 1.4f * MathF.Sin(angle), Gold, 16);
            }
        }
        if (hatchTick < SneezeAt) return;
        hatchTick = cracks = 0;
        foreach (var c in crystals) c.Lit = false;
        balls.Add(new Ball(34, 35, 0.85f, 1.25f));
        balls.Add(new Ball(29, 29, -0.85f, -1.25f));
        particles.Burst(29, 30, 5, 3, Color.OrangeRed, 9);
    }

    // A 180-degree seat transform is its own inverse. Both ends use the same table geometry.
    private static float FromSeat(float coordinate, int seat) => seat == 0 ? coordinate : 63 - coordinate;
    private static float FromVelocity(float velocity, int seat) => seat == 0 ? velocity : -velocity;
}
