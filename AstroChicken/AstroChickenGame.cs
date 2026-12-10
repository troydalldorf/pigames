using System.Diagnostics;
using Core;
using Core.Fonts;
using Core.Scores;

namespace AstroChicken;

public sealed class SoloAstroChicken : AstroChicken, IHighScoreGame
{
    public SoloAstroChicken() : base(versus: false) { }

    public string HighScoreKey => "astro-chicken";
    public string HighScoreTitle => "ASTRO CHICKEN";
    public int FinalScore => Deliveries;
}

public partial class AstroChicken : IDuoPlayableGameElement, IOwnButtonLights, IClockTimed
{
    private const int HomeX = 32, HomeY = 58;
    private const int RaceGoal = 3, BoostTicks = 5, RechargeTicks = 38;
    private const double StepMs = 1000.0 / 30;
    private static readonly int[] EggSites = { 18, 48, 10, 38, 54, 25 };
    private readonly bool versus;
    private readonly Pilot[] pilots;
    private readonly Lane[] lanes;
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private double lastMs, accumulatedMs;
    private bool launched, secondLampCleared;
    private int tick;

    private sealed class Pilot
    {
        public float X = HomeX, Y = HomeY, BoostX, BoostY;
        public int Deliveries, Lives = 3, Recovery, Boost, Recharge, Celebration;
        public bool Carrying, GreenHeld, GreenPressed, FacingRight = true;
        public bool? Lamp;
        public JoystickDirection Stick;
        public int EggX => EggSites[Deliveries % EggSites.Length];
    }

    private sealed class Lane
    {
        public readonly int Y, Spacing;
        public readonly float Speed;
        private float offset;

        public Lane(int y, int spacing, float speed, int start) =>
            (Y, Spacing, Speed, offset) = (y, spacing, speed, start);

        public void Advance(float difficulty) =>
            offset = (offset + Speed * difficulty + Spacing) % Spacing;

        // Start off-panel so both clipped sprites and collisions agree at the edges.
        public int FirstX => (int)MathF.Round(offset) - Spacing;

        public bool Hits(Pilot pilot)
        {
            if (Math.Abs(pilot.Y - Y) > 3.5f) return false;
            for (var x = FirstX; x < 70; x += Spacing)
                if (Math.Abs(pilot.X - x) <= 4) return true;
            return false;
        }
    }

    public AstroChicken() : this(versus: true) { }

    public AstroChicken(IFontFactory fontFactory) : this() { }

    protected AstroChicken(bool versus)
    {
        this.versus = versus;
        pilots = versus ? new[] { new Pilot(), new Pilot() } : new[] { new Pilot() };
        lanes = versus
            ? new[] { new Lane(42, 40, -0.63f, 19), new Lane(50, 51, 0.84f, 7) }
            : new[] { new Lane(17, 43, -0.78f, 11), new Lane(28, 52, 1.03f, 30),
                      new Lane(39, 36, -0.64f, 24), new Lane(49, 54, 0.82f, 8) };
    }

    private Pilot First => pilots[0];
    protected int Deliveries => First.Deliveries;
    private int EggY => versus ? 35 : 9;
    public GameOverState State { get; private set; }

    public void HandleInput(IPlayerConsole console) => ReadPilot(First, console);

    public void Handle2PInput(IPlayerConsole console)
    {
        if (versus) ReadPilot(pilots[1], console);
        else if (!secondLampCleared)
        {
            console.LightButtons(false, false, false, false);
            secondLampCleared = true;
        }
    }

    private void ReadPilot(Pilot p, IPlayerConsole console)
    {
        p.Stick = console.ReadJoystick();
        var green = console.ReadButtons().IsGreenPushed();
        p.GreenPressed |= green && !p.GreenHeld;
        p.GreenHeld = green;
        var lamp = p.Recharge == 0 && p.Recovery == 0;
        if (p.Lamp != lamp || tick % 60 == 0)
        {
            console.LightButtons(false, lamp, false, false);
            p.Lamp = lamp;
        }
    }

    public void Update()
    {
        var now = clock.Elapsed.TotalMilliseconds;
        var elapsed = now - lastMs;
        lastMs = now;
        Advance(elapsed);
    }

    internal void Advance(double elapsed)
    {
        // A pause or a suspended cabinet must not catch up a whole flight at once.
        accumulatedMs += elapsed > 250 ? StepMs : elapsed;
        while (accumulatedMs >= StepMs)
        {
            Step();
            accumulatedMs -= StepMs;
        }
    }

    private void Step()
    {
        if (State != GameOverState.None) return;
        tick++;
        if (!launched)
        {
            launched = pilots.Any(p => p.GreenPressed);
        }
        else
        {
            var difficulty = versus ? 1 : 1 + 0.10f * Math.Min(First.Deliveries, 8);
            foreach (var lane in lanes) lane.Advance(difficulty);
            foreach (var pilot in pilots) Fly(pilot);
            if (versus)
            {
                var firstWon = First.Deliveries == RaceGoal;
                var secondWon = pilots[1].Deliveries == RaceGoal;
                if (firstWon && secondWon) State = GameOverState.Draw;
                else if (firstWon) State = GameOverState.Player1Wins;
                else if (secondWon) State = GameOverState.Player2Wins;
            }
            else if (First.Lives == 0 && First.Recovery == 0)
                State = GameOverState.EndOfGame;
        }
        foreach (var pilot in pilots) pilot.GreenPressed = false;
    }

    private void Fly(Pilot p)
    {
        if (p.Recovery > 0)
        {
            if (--p.Recovery == 0) (p.X, p.Y) = (HomeX, HomeY);
            return;
        }
        if (p.Celebration > 0) p.Celebration--;
        if (p.Recharge > 0) p.Recharge--;
        float dx = (p.Stick.IsRight() ? 1 : 0) - (p.Stick.IsLeft() ? 1 : 0);
        float dy = (p.Stick.IsDown() ? 1 : 0) - (p.Stick.IsUp() ? 1 : 0);
        if (dx != 0 && dy != 0) { dx *= 0.7071f; dy *= 0.7071f; }
        if (p.GreenPressed && p.Recharge == 0)
        {
            if (dx == 0 && dy == 0) dy = p.Carrying ? 1 : -1;
            (p.BoostX, p.BoostY) = (dx, dy);
            p.Boost = BoostTicks;
            p.Recharge = RechargeTicks;
        }

        var boosting = p.Boost > 0;
        if (boosting)
        {
            (dx, dy) = (p.BoostX, p.BoostY);
            p.Boost--;
        }
        if (dx != 0) p.FacingRight = dx > 0;
        var speed = boosting ? 2.6f : 0.96f;
        p.X = Math.Clamp(p.X + dx * speed, 4, 59);
        p.Y = Math.Clamp(p.Y + dy * speed, EggY, HomeY);

        if (!boosting && lanes.Any(lane => lane.Hits(p)))
        {
            p.Carrying = false;
            p.Recovery = 22;
            p.Celebration = p.Recharge = 0;
            if (!versus) p.Lives--;
        }
        else if (!p.Carrying && Math.Abs(p.X - p.EggX) <= 4 && p.Y <= EggY + 2)
            p.Carrying = true;
        else if (p.Carrying && Math.Abs(p.X - HomeX) <= 6 && p.Y >= HomeY - 2)
        {
            p.Carrying = false;
            p.Deliveries++;
            p.Celebration = 19;
        }
    }
}
