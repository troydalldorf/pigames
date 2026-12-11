using Core;
using Core.Scores;
using Core.Sounds;

namespace RootBeerTapper;

public sealed partial class RootBeerTapperGame : IPlayableGameElement, IHighScoreGame
{
    private const int LaneCount = 4;
    private const int FillTime = 10;
    private const float PushDistance = 18;
    private static int Door(int lane) => 12 - lane * 3;
    private static int Tap(int lane) => 50 + lane * 2;

    private enum Phase { Title, Serving, Spill, ShiftClear }
    private sealed class Guest
    {
        public int Lane, Style, DrinkTime;
        public float X, PushLeft;
        public bool Thirsty => DrinkTime == 0 && PushLeft == 0;
    }

    private sealed class Mug
    {
        public float X;
        public int Lane;
        public bool Empty;
    }

    private readonly List<Guest> guests = new();
    private readonly List<Mug> mugs = new();
    private readonly int[] tips = new int[LaneCount];
    private readonly Random random = new();
    private Phase phase;
    private int shift = 1, lives = 3, score, remaining, nextArrival;
    private int lane, fill, tick, timer, faultLane, repeatIn, lastMove;
    private bool green, needsRelease;
    private int move, walk, departures;
    private float bartenderX;
    private string fault = "";

    public int FinalScore => score;
    public string HighScoreKey => "root-beer-tapper";
    public string HighScoreTitle => "TAPPER";
    public GameOverState State { get; private set; }

    public void HandleInput(IPlayerConsole console)
    {
        var stick = console.ReadJoystick();
        move = stick.IsUp() ? -1 : stick.IsDown() ? 1 : 0;
        walk = stick.IsLeft() ? -1 : stick.IsRight() ? 1 : 0;
        green = console.ReadButtons().IsGreenPushed();
    }

    public void Update()
    {
        if (State != GameOverState.None) return;
        tick++;
        switch (phase)
        {
            case Phase.Title:
                if (green) StartShift();
                return;
            case Phase.Spill:
                if (--timer > 0) return;
                if (lives == 0) State = GameOverState.ScoreComplete;
                else OpenBar();
                return;
            case Phase.ShiftClear:
                if (--timer == 0)
                {
                    shift++;
                    StartShift();
                }
                return;
        }

        TendBar();
        SlideMugs();
        if (phase != Phase.Serving) return;
        MoveGuests();
        if (phase != Phase.Serving) return;

        if (remaining > 0 && --nextArrival <= 0)
        {
            // A crowded doorway can reopen after the next serve.
            var first = random.Next(LaneCount);
            for (var i = 0; i < LaneCount; i++)
            {
                var door = (first + i) % LaneCount;
                if (guests.Exists(g => g.Lane == door && g.X < Door(door) + 9)) continue;
                AddGuest(door, Door(door) + 2);
                break;
            }
            nextArrival = Math.Max(25, 76 - shift * 5);
        }
        if (remaining == 0 && guests.Count == 0 && mugs.Count == 0)
        {
            score += 250;
            Sfx.Play(Sfx.LevelUp);
            phase = Phase.ShiftClear;
            timer = 55;
        }
    }

    private void StartShift()
    {
        remaining = 5 + Math.Min(shift, 12) * 2;
        OpenBar();
    }

    private void OpenBar()
    {
        guests.Clear();
        mugs.Clear();
        Array.Clear(tips);
        lane = fill = repeatIn = lastMove = 0;
        bartenderX = Tap(lane);
        needsRelease = green;
        phase = Phase.Serving;
        // The first two customers show both outcomes: an early serve sends one
        // through the door, while the one further along will send a glass back.
        AddGuest(0, Door(0) + 5);
        if (remaining > 0) AddGuest(2, Door(2) + 22);
        nextArrival = 70;
    }

    private void AddGuest(int atLane, float x)
    {
        guests.Add(new Guest { Lane = atLane, X = x, Style = random.Next(4) });
        remaining--;
    }

    private void TendBar()
    {
        // A release and a lane change on the same poll serve the bar just filled.
        if (!green && fill == FillTime)
        {
            mugs.Add(new Mug { Lane = lane, X = Tap(lane) - 1 });
            Sfx.Play(Sfx.Whoosh, 0.6f, 1.2f);
        }
        if (move != 0 && (move != lastMove || --repeatIn <= 0))
        {
            lane = (lane + move + LaneCount) % LaneCount;
            repeatIn = 9;
            Sfx.Play(Sfx.Tick);
            bartenderX = Tap(lane);
            fill = 0;
        }
        lastMove = move;
        if (move == 0)
            bartenderX = Math.Clamp(bartenderX + walk * 0.9f, Door(lane), Tap(lane));
        if (tips[lane] != 0 && Math.Abs(bartenderX - tips[lane]) < 2)
        {
            tips[lane] = 0;
            score += 150;
            Sfx.Play(Sfx.Coin);
        }
        if (!green)
        {
            needsRelease = false;
            fill = 0;
        }
        else if (bartenderX < Tap(lane)) fill = 0;
        else if (!needsRelease)
        {
            var before = fill;
            fill = Math.Min(FillTime, fill + 1);
            if (fill != before) Sfx.Play(fill == FillTime ? Sfx.Click : Sfx.Splash, fill == FillTime ? 1 : 0.15f, 1 + fill * 0.05f);
        }
    }

    private void SlideMugs()
    {
        for (var i = mugs.Count - 1; i >= 0; i--)
        {
            var mug = mugs[i];
            if (mug.Empty)
            {
                mug.X += 0.64f + Math.Min(shift - 1, 8) * 0.035f;
                if (lane == mug.Lane && Math.Abs(bartenderX - mug.X) < 1.5f)
                {
                    mugs.RemoveAt(i);
                    score += 25;
                    Sfx.Play(Sfx.Pickup);
                }
                else if (mug.X >= Tap(mug.Lane)) { Spill(mug.Lane, "MISSED GLASS"); return; }
                continue;
            }

            var previous = mug.X;
            mug.X -= 1.25f;
            Guest? receiver = null;
            foreach (var guest in guests)
                if (guest.Lane == mug.Lane && guest.Thirsty && guest.X <= previous + 2 &&
                    guest.X >= mug.X - 2 && (receiver == null || guest.X > receiver.X))
                    receiver = guest;

            if (receiver != null)
            {
                receiver.PushLeft = PushDistance;
                if (receiver.X - PushDistance <= Door(receiver.Lane) && ++departures % 3 == 0)
                    tips[receiver.Lane] = (int)receiver.X;
                mugs.RemoveAt(i);
                score += 50;
                Sfx.Play(Sfx.Scrape, 1.2f, 0.8f);
            }
            else if (mug.X <= Door(mug.Lane)) { Spill(mug.Lane, "WASTED DRINK"); return; }
        }
    }

    private void MoveGuests()
    {
        for (var i = guests.Count - 1; i >= 0; i--)
        {
            var guest = guests[i];
            if (guest.PushLeft > 0)
            {
                const float slide = 0.75f;
                guest.X -= slide;
                guest.PushLeft -= slide;
                if (guest.X <= Door(guest.Lane))
                {
                    guests.RemoveAt(i);
                    score += 100;
                    Sfx.Play(Sfx.Pop);
                }
                else if (guest.PushLeft == 0) guest.DrinkTime = 22;
            }
            else if (guest.DrinkTime > 0)
            {
                if (--guest.DrinkTime == 0)
                {
                    mugs.Add(new Mug { Lane = guest.Lane, X = guest.X + 2, Empty = true });
                    Sfx.Play(Sfx.Bounce, 0.8f, 0.8f);
                }
            }
            else
            {
                guest.X += 0.115f + Math.Min(shift - 1, 10) * 0.014f;
                if (guest.X >= Tap(guest.Lane)) { Spill(guest.Lane, "TOO THIRSTY"); return; }
            }
        }
    }

    private void Spill(int atLane, string reason)
    {
        remaining += guests.Count;
        // A stray glass can break after the last customer has gone.
        remaining = Math.Max(1, remaining);
        lives--;
        Sfx.Play(Sfx.Die);
        phase = Phase.Spill;
        fault = reason;
        faultLane = atLane;
        timer = 50;
    }
}
