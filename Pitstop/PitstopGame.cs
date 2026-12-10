using System.Diagnostics;
using Core;
using Core.Scores;

namespace Pitstop;

public sealed partial class PitstopGame : IPlayableGameElement, IHighScoreGame
{
    private enum Phase { Grid, Countdown, Racing, Pit, Result }
    private const float MaxSpeed = 52;
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private TimeSpan previousTime;
    private Phase phase;
    private int course;
    private Circuit Track => Circuit.All[course];
    private float distance, speed, lane, raceTime, contactDelay, countdown;
    private float fuel = 100;
    private readonly float[] tires = { 100, 100, 100, 100 }; // front L/R, rear L/R
    private int lastPitLap = -1, station = 4;
    private int removedWheel = -1;
    private bool carryingSpare;
    private bool serviceArmed;
    private string result = "";
    private JoystickDirection stick, stickChange;
    private Buttons buttons, pressed;

    private sealed class Rival
    {
        public float Distance, Cruise, Lane, PitTime;
        public bool Serviced;
    }

    private readonly Rival[] rivals = Enumerable.Range(0, 5).Select(i => new Rival
    {
        Distance = 8 + 11 * i, Cruise = 36 + 2 * i, Lane = (i % 3 - 1) * .59f
    }).ToArray();

    private int LapIndex => (int)(distance / Circuit.Length);
    private bool PitOpen => distance % Circuit.Length >= .80f * Circuit.Length && lastPitLap != LapIndex;
    private int Place => 1 + rivals.Count(r => r.Distance > distance || r.Distance >= Circuit.Finish);

    public GameOverState State { get; private set; }
    public string HighScoreTitle => Track.Name;
    public string HighScoreKey => $"pitstop-{course + 1}";
    public int FinalScore { get; private set; }

    public void HandleInput(IPlayerConsole console)
    {
        var next = console.ReadButtons();
        pressed = next & ~buttons;
        buttons = next;
        var direction = console.ReadJoystick();
        stickChange = direction == stick ? JoystickDirection.None : direction;
        stick = direction;
    }

    public void Update()
    {
        var now = clock.Elapsed;
        var elapsed = (now - previousTime).TotalSeconds;
        previousTime = now;
        // A pause or menu wait must not advance the race.
        Advance((float)(elapsed > .25 ? 1.0 / 30 : elapsed));
    }

    private void Advance(float dt)
    {
        switch (phase)
        {
            case Phase.Grid:
                var offset = Horizontal(stickChange);
                course = (course + offset + Circuit.All.Length) % Circuit.All.Length;
                if (pressed.IsGreenPushed())
                {
                    countdown = 3;
                    phase = Phase.Countdown;
                }
                break;
            case Phase.Countdown:
                countdown -= dt;
                if (countdown <= 0) phase = Phase.Racing;
                break;
            case Phase.Racing:
                if (PitOpen && pressed.IsBluePushed())
                {
                    lastPitLap = LapIndex;
                    speed = 0;
                    station = 4;
                    serviceArmed = !buttons.IsGreenPushed();
                    phase = Phase.Pit;
                }
                else Drive(dt);
                break;
            case Phase.Pit:
                AdvanceField(dt);
                Service(dt);
                break;
            case Phase.Result:
                if (pressed.IsGreenPushed()) State = GameOverState.ScoreComplete;
                break;
        }
        pressed = Buttons.None;
        stickChange = JoystickDirection.None;
    }

    private static int Horizontal(JoystickDirection direction) =>
        (direction.IsRight() ? 1 : 0) - (direction.IsLeft() ? 1 : 0);

    private void Drive(float dt)
    {
        AdvanceField(dt);
        var curve = Track.Curve(distance);
        var rough = Math.Abs(lane) > .90f;
        var acceleration = buttons.IsRedPushed() ? -41 : buttons.IsGreenPushed() ? 16 : -6;
        speed = Math.Clamp(speed + acceleration * dt, 0, MaxSpeed);
        if (rough && speed > 24) speed = Math.Max(24, speed - 37 * dt);
        var rate = speed / MaxSpeed;
        lane = Math.Clamp(lane + (Horizontal(stick) * 1.65f - curve * rate * rate * .96f) * dt, -1.16f, 1.16f);
        var travel = speed * dt;
        distance = Math.Min(Circuit.Finish, distance + travel);
        fuel = Math.Max(0, fuel - travel * (.034f + .009f * rate) - .025f * dt);
        for (var i = 0; i < tires.Length; i++)
        {
            var outside = i % 2 == 0 ? Math.Max(0, curve) : Math.Max(0, -curve);
            tires[i] -= travel * (.015f + outside * rate * .018f + (rough ? .055f : 0));
        }

        contactDelay = Math.Max(0, contactDelay - dt);
        foreach (var rival in rivals)
        {
            if (rival.PitTime > 0 || rival.Distance >= Circuit.Finish || contactDelay > 0) continue;
            var gap = Gap(rival);
            if (Math.Abs(gap) > 3.5f || Math.Abs(rival.Lane - lane) > .28f) continue;
            var wheel = (gap >= 0 ? 0 : 2) + (rival.Lane > lane ? 1 : 0);
            tires[wheel] -= 15;
            speed *= .72f;
            contactDelay = 1.1f;
        }

        if (distance >= Circuit.Finish) EndRace("FINISH");
        else if (fuel <= 0) EndRace("OUT OF FUEL");
        else if (tires.Any(t => t <= 0)) EndRace("BLOWOUT");
    }

    private float Gap(Rival rival) =>
        (float)Math.IEEERemainder(rival.Distance - distance, Circuit.Length);

    private void AdvanceField(float dt)
    {
        raceTime += dt;
        foreach (var rival in rivals)
        {
            if (rival.Distance >= Circuit.Finish) continue;
            if (rival.PitTime > 0)
            {
                rival.PitTime = Math.Max(0, rival.PitTime - dt);
                continue;
            }
            var pace = rival.Cruise - 5 * Math.Abs(Track.Curve(rival.Distance));
            rival.Distance = Math.Min(Circuit.Finish, rival.Distance + pace * dt);
            if (!rival.Serviced && rival.Distance >= 1.85f * Circuit.Length)
            {
                rival.Serviced = true;
                rival.PitTime = 7;
            }
        }
    }

    private void Service(float dt)
    {
        var column = Math.Clamp(station % 2 + Horizontal(stickChange), 0, 1);
        var vertical = (stickChange.IsDown() ? 1 : 0) - (stickChange.IsUp() ? 1 : 0);
        var row = Math.Clamp(station / 2 + vertical, 0, 2);
        station = 2 * row + column;
        if (!buttons.IsGreenPushed()) serviceArmed = true;
        if (!serviceArmed || !buttons.IsGreenPushed()) return;

        if (station == 4 && removedWheel < 0)
            fuel = Math.Min(100, fuel + 25 * dt);
        if (!pressed.IsGreenPushed()) return;

        if (station == 4 && removedWheel >= 0)
            carryingSpare = true;
        else if (station < 4 && removedWheel < 0 && tires[station] < 100)
            removedWheel = station;
        else if (station == removedWheel && carryingSpare)
        {
            tires[station] = 100;
            removedWheel = -1;
            carryingSpare = false;
        }
        else if (station == 5 && removedWheel < 0)
        {
            phase = Phase.Racing;
            lane = .72f;
            speed = 18;
            contactDelay = 1;
        }
    }

    private void EndRace(string reason)
    {
        result = reason;
        phase = Phase.Result;
        FinalScore = (int)distance;
        if (distance >= Circuit.Finish)
            FinalScore += 1000 * (7 - Place) + Math.Max(0, 600 - (int)raceTime);
    }
}
