using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Effects;
using Core.Inputs;
using Core.Scores;

namespace CardSharp;

/// <summary>
/// Card Sharp: a tall, scrolling pinball table. Knock down the A, K, Q and J card targets for a
/// Royal; roll through the four suit lanes to raise the bonus multiplier. Two players take turns
/// ball by ball, and the table turns to face whoever is shooting.
/// </summary>
public sealed partial class CardSharpGame : IDuoPlayableGameElement, IOwnButtonLights, IHighScoreGame, IClockTimed
{
    private const double StepMs = 1000.0 / 30;
    internal const int BallsPerGame = 3;
    private const int SaverTicks = 150, CardResetTicks = 40, DrainTicks = 75, TurnTicks = 50;

    internal enum Phase { Plunge, Play, Drained, Turn, Over }

    internal sealed class Player
    {
        public int Score, BallsLeft = BallsPerGame, Royals, ExtraBalls, BallNumber = 1;
        public readonly bool[] Suits = new bool[4];
        public readonly bool[] CardsDown = new bool[4];
        // The left outlane kickback starts lit, fires once, and is relit by a Royal or a full set of suits.
        public bool Kickback = true;
    }

    private sealed class Seat
    {
        public bool Left, Right, Pull;
        public bool LeftPressed, RightPressed;
        public bool? Lamp;
    }

    private readonly Func<double> clock;
    private double lastMs, remainder;
    private readonly Seat[] seats = { new(), new() };
    private readonly Particles particles = new(gravity: 0.03f, maxParticles: 90);
    private readonly ScreenShake shake = new();
    private readonly List<Ring> rings = new();
    private int tick, phaseTick, saver, cardReset, skillLane, banner;
    private bool skillArmed, wasPulling, saveAvailable;
    private string bannerText = "";
    private Color bannerColor = Color.White;
    private float camera = Table.Height - ViewHeight;

    public CardSharpGame(int players = 1, Func<double>? clockMs = null)
    {
        Players = Enumerable.Range(0, Math.Clamp(players, 1, 2)).Select(_ => new Player()).ToArray();
        clock = clockMs ?? (() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency);
        lastMs = clock();
        Table.Hit = OnHit;
        Table.Rollover = OnRollover;
        NewBall();
    }

    internal readonly Table Table = new();
    internal readonly Player[] Players;
    internal int Current { get; private set; }
    internal Phase Stage { get; private set; }
    internal Ball Ball { get; private set; } = new(Table.LaneX, Table.PlungerTop(0));
    internal float Pull { get; private set; }
    internal int Multiplier { get; private set; } = 1;
    internal int CardsThisBall { get; private set; }
    internal int SkillLane => skillLane;
    private Player Up => Players[Current];

    public GameOverState State { get; private set; }
    public int FinalScore => Players.Max(p => p.Score);
    public string HighScoreTitle => Players.Length == 1 ? "CARD SHARP 1P" : "CARD SHARP 2P";
    public string HighScoreKey => Players.Length == 1 ? "card-sharp-1p" : "card-sharp-2p";

    public void HandleInput(IPlayerConsole console) => Read(console, 0);
    public void Handle2PInput(IPlayerConsole console) => Read(console, 1);

    private void Read(IPlayerConsole console, int seat)
    {
        var s = seats[seat];
        var playing = seat < Players.Length;
        // The far player's stick is turned so that left is their own left.
        var stick = playing ? (seat == 0 ? console : new PlayerConsoleInversionDecorator(console)).ReadJoystick() : JoystickDirection.None;
        var buttons = playing ? console.ReadButtons() : Buttons.None;
        var green = buttons.IsGreenPushed();
        var left = green || stick.IsLeft();
        var right = green || stick.IsRight();
        s.LeftPressed |= left && !s.Left;
        s.RightPressed |= right && !s.Right;
        (s.Left, s.Right) = (left, right);
        s.Pull = stick.IsDown() || buttons.IsRedPushed() || buttons.IsBluePushed() || buttons.IsYellowPushed();

        var mine = playing && seat == Current && Stage != Phase.Over;
        var lamp = mine && (Stage == Phase.Plunge ? tick % 20 < 12 : Stage == Phase.Play);
        if (s.Lamp == lamp && tick % 60 != 0) return;
        // Green flips; the other three pull the plunger, so they light while the ball waits on it.
        var plunge = mine && Stage == Phase.Plunge;
        console.LightButtons(plunge, lamp, plunge, plunge);
        s.Lamp = lamp;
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
        phaseTick++;
        particles.Update();
        shake.Update();
        foreach (var r in rings) r.Update();
        rings.RemoveAll(r => !r.Active);
        if (banner > 0) banner--;
        foreach (var c in Table.Parts)
            if (c.Flash > 0) c.Flash--;

        var seat = seats[Current];
        var flippersLive = Stage is Phase.Plunge or Phase.Play;
        for (var side = 0; side < 2; side++)
        {
            var f = Table.Flippers[side];
            f.Held = flippersLive && (side == 0 ? seat.Left : seat.Right);
            f.Pending = flippersLive && (side == 0 ? seat.LeftPressed : seat.RightPressed);
        }
        // Lane change: a flipper press shifts the lit suits, to line a gap up with the ball.
        if (Stage == Phase.Play && seat.LeftPressed != seat.RightPressed) ShiftSuits(seat.LeftPressed ? -1 : 1);
        foreach (var s in seats) s.LeftPressed = s.RightPressed = false;
        Table.UpdateFlippers();

        if (cardReset > 0 && --cardReset == 0) ResetCards();

        switch (Stage)
        {
            case Phase.Plunge:
                Plunge(seat);
                break;
            case Phase.Play:
                if (saver > 0) saver--;
                Table.Move(Ball, Pull);
                if (Up.Kickback && Ball.X < 6.5f && Ball.Y > 84 && Ball.Y < 100) Kick();
                Ball.Trail.Push(Ball.X - 0.5f, Ball.Y - 0.5f);
                if (Table.InPlungerLane(Ball) && Ball.Y >= Table.PlungerTop(0) - 0.2f && Math.Abs(Ball.Vy) < 0.05f)
                    Stage = Phase.Plunge; // It fell back down the lane: shoot it again.
                else if (Ball.Y > Table.Height + 2) Drain();
                break;
            case Phase.Drained:
                if (phaseTick >= DrainTicks) NextBall();
                break;
            case Phase.Turn:
                if (phaseTick >= TurnTicks) Begin(Phase.Plunge);
                break;
        }
        FollowBall();
    }

    private void Plunge(Seat seat)
    {
        // The skill-shot lane walks along the top until the player starts to pull, then holds still.
        if (!wasPulling && phaseTick % 15 == 0) skillLane = (skillLane + 1) % 4;
        var top = Table.PlungerTop(Pull);
        Ball.X = Table.LaneX;
        Ball.Y = top;
        Ball.Vx = Ball.Vy = 0;
        if (seat.Pull)
        {
            Pull = Math.Min(1, Pull + 1f / 30);
            wasPulling = true;
            return;
        }
        if (!wasPulling) return;
        // Release: the spring throws the ball up the lane, harder the further it was drawn.
        wasPulling = false;
        Ball.Vy = -(2.3f + 1.3f * Pull);
        Pull = 0;
        Ball.Y = Table.PlungerTop(0);
        Ball.Trail.Clear();
        skillArmed = true;
        // One save per ball: a launch after a save gets no second one.
        saver = saveAvailable ? SaverTicks : 0;
        Stage = Phase.Play;
    }

    private void FollowBall()
    {
        var target = Stage == Phase.Plunge ? Table.Height - ViewHeight : Math.Clamp(Ball.Y - 30, 0, Table.Height - ViewHeight);
        camera += (target - camera) * 0.3f;
    }

    private void OnHit(Capsule c)
    {
        switch (c.Part)
        {
            case Part.Bumper:
                Score(100);
                particles.Burst(c.X0, c.Y0, 4, 2, BumperColor(c.Index), 10);
                break;
            case Part.Sling:
                Score(10);
                break;
            case Part.Card:
                c.Active = false;
                Up.CardsDown[c.Index] = true;
                CardsThisBall++;
                Score(1000);
                particles.Burst(c.X0, (c.Y0 + c.Y1) / 2, 6, 3, CardInk(c.Index), 14);
                if (Up.CardsDown.All(down => down)) Royal();
                break;
        }
    }

    private void Royal()
    {
        Up.Royals++;
        Up.Kickback = true;
        Score(10000 * Multiplier);
        Show("ROYAL!", Gold);
        shake.Start(8, sidewaysOnly: true);
        rings.Add(new Ring(28.5f, 59, 1.6f, 30) { Color = Gold, AltColor = Color.Crimson });
        cardReset = CardResetTicks;
        if (Up.Royals % 2 != 0) return;
        Up.ExtraBalls++;
        Show("EXTRA BALL", Color.LightGreen);
    }

    private void Kick()
    {
        Up.Kickback = false;
        Ball.X = 4.5f;
        Ball.Vx = 0.25f;
        Ball.Vy = -3.3f;
        Score(250);
        Show("KICKBACK", Color.LightGreen);
        shake.Start(4, sidewaysOnly: true);
        particles.Burst(4.5f, 99, 4, 2, Color.LightGreen, 10);
    }

    private void ResetCards()
    {
        Array.Clear(Up.CardsDown);
        foreach (var card in Table.Cards) card.Active = true;
    }

    private void OnRollover(int lane)
    {
        Score(500);
        if (skillArmed)
        {
            skillArmed = false;
            if (lane == skillLane)
            {
                Score(5000);
                Show("SKILL SHOT", Color.Cyan);
            }
        }
        Up.Suits[lane] = true;
        if (!Up.Suits.All(lit => lit)) return;
        Array.Clear(Up.Suits);
        if (Multiplier < 5) Multiplier++;
        Up.Kickback = true;
        Show($"BONUS X{Multiplier}", Color.Orange);
        rings.Add(new Ring(30, RollerY, 1.4f, 20) { Color = Color.Orange, AltColor = Color.White });
    }

    private const int RollerY = 22;

    private void ShiftSuits(int by)
    {
        var s = Up.Suits;
        var copy = (bool[])s.Clone();
        for (var i = 0; i < 4; i++) s[(i + by + 4) % 4] = copy[i];
    }

    private void Score(int points) => Up.Score += points;

    private void Show(string text, Color color)
    {
        bannerText = text;
        bannerColor = color;
        banner = 50;
    }

    private void Drain()
    {
        if (saver > 0)
        {
            Show("BALL SAVED", Color.LightGreen);
            Ball = new Ball(Table.LaneX, Table.PlungerTop(0));
            Begin(Phase.Plunge);
            saver = 0;
            saveAvailable = false;
            return;
        }
        var bonus = 1000 * CardsThisBall * Multiplier;
        Score(bonus);
        Show(bonus > 0 ? $"BONUS {bonus}" : "BALL OVER", Color.Orange);
        Begin(Phase.Drained);
    }

    private void NextBall()
    {
        if (Up.ExtraBalls > 0)
        {
            Up.ExtraBalls--;
            NewBall();
            Show("SHOOT AGAIN", Color.LightGreen);
            Begin(Phase.Plunge);
            return;
        }
        Up.BallsLeft--;
        if (Up.BallsLeft > 0) Up.BallNumber++;
        var next = Enumerable.Range(1, Players.Length).Select(i => (Current + i) % Players.Length)
            .FirstOrDefault(i => Players[i].BallsLeft > 0, -1);
        if (next < 0)
        {
            Stage = Phase.Over;
            State = Players.Length == 1 ? GameOverState.ScoreComplete
                : Players[0].Score == Players[1].Score ? GameOverState.Draw
                : Players[0].Score > Players[1].Score ? GameOverState.Player1Wins : GameOverState.Player2Wins;
            return;
        }
        var turnChanges = next != Current;
        Current = next;
        NewBall();
        if (turnChanges)
        {
            Show($"PLAYER {Current + 1}", Current == 0 ? P1Color : P2Color);
            Begin(Phase.Turn);
        }
        else Begin(Phase.Plunge);
    }

    /// <summary>A fresh ball on the plunger, with the table set the way this player left it.</summary>
    private void NewBall()
    {
        Ball = new Ball(Table.LaneX, Table.PlungerTop(0));
        Multiplier = 1;
        CardsThisBall = 0;
        cardReset = 0;
        saver = 0;
        saveAvailable = true;
        Pull = 0;
        wasPulling = false;
        if (Up.CardsDown.All(d => d)) Array.Clear(Up.CardsDown);
        for (var i = 0; i < 4; i++) Table.Cards[i].Active = !Up.CardsDown[i];
        camera = Table.Height - ViewHeight;
    }

    private void Begin(Phase phase)
    {
        Stage = phase;
        phaseTick = 0;
    }
}
