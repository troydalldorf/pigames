using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Effects;
using Core.Sounds;

namespace Brinepop;

public enum BrinepopMode { Solo, Coop }

internal enum Phase { Intro, Playing, Pickup, Results }

// Two axolotls share one grotto from opposite seats: player 2 lives upside down on the
// undersides of the shelves. Bubbles trap crabs, float off toward the far seat, and burst
// in chains; popped crabs leave pearls.
public sealed partial class BrinepopGame : IDuoPlayableGameElement, IOwnButtonLights, IClockTimed
{
    private const double StepMs = 1000.0 / 30;
    internal const int MaxBubbles = 14;
    // Neighbours this close (centre to centre, each axis) burst along with a popping bubble.
    internal const int ChainReach = 8;

    private readonly Func<double> clock;
    private double lastMs, remainder;
    private readonly MusicLoop music = new();
    private int tick, phaseTicks;
    internal readonly BrinepopMode Mode;
    internal int Room { get; private set; }
    internal int Hearts { get; private set; } = 3;
    internal int Score { get; private set; }
    internal Phase Stage { get; private set; }
    internal readonly Axolotl[] Players;
    internal readonly List<Crab> Crabs = new();
    internal readonly List<Bubble> Bubbles = new();
    internal readonly List<Pearl> Pearls = new();
    private readonly Particles foam = new(gravity: 0.015f);
    private readonly FloatingText[] notes = { new(), new() };
    private readonly List<Ring> rings = new();
    private readonly Random rng;
    private int hurryBanner;
    // Ticks spent in this room (restarted when a heart is lost); drives the hurry-up.
    internal int RoomTicks { get; private set; }
    internal Undertow? Whirlpool { get; private set; }
    public GameOverState State { get; private set; }

    // After this long in a room every crab gets angry; the Undertow arrives UndertowDelay later.
    internal int HurryAt => 900 - Math.Min(Room * 12, 300);
    internal const int UndertowDelay = 300;

    public BrinepopGame(BrinepopMode mode = BrinepopMode.Solo, Func<double>? clockMs = null, int? seed = null)
    {
        Mode = mode;
        rng = seed is int s ? new Random(s) : new Random();
        Players = mode == BrinepopMode.Coop ? new[] { new Axolotl(1), new Axolotl(-1) } : new[] { new Axolotl(1) };
        clock = clockMs ?? (() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency);
        lastMs = clock();
        StartRoom();
    }

    private Grotto Here => Grotto.Rooms[Room];

    private void StartRoom()
    {
        Bubbles.Clear();
        Pearls.Clear();
        Crabs.Clear();
        foreach (var start in Here.Crabs) Crabs.Add(new Crab(start) { ThinkIn = 20 + rng.Next(40) });
        foreach (var player in Players) player.Respawn();
        RoomTicks = 0;
        Whirlpool = null;
        hurryBanner = 0;
        Stage = Phase.Intro;
        // The tide drains for the first second, then the room's card shows.
        phaseTicks = Room == 0 ? 90 : 60;
        introLength = phaseTicks;
    }

    public void HandleInput(IPlayerConsole console) => ReadConsole(console, Players[0]);

    public void Handle2PInput(IPlayerConsole console)
    {
        if (Players.Length > 1) ReadConsole(console, Players[1]);
    }

    private void ReadConsole(IPlayerConsole console, Axolotl player)
    {
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        var active = Stage is Phase.Playing or Phase.Pickup;
        var pressed = buttons & ~player.Held;
        player.Held = buttons;
        // The runner delivers raw seat-local directions for both consoles.
        player.Walk = player.Gravity * ((stick.IsRight() ? 1 : 0) - (stick.IsLeft() ? 1 : 0));
        player.Jump |= active && pressed.IsGreenPushed();
        player.Blow |= Stage == Phase.Playing && pressed.IsBluePushed();

        var lamps = (Green: active && player.Grounded, Blue: Stage == Phase.Playing && player.Cooldown == 0);
        if (player.Lamps != lamps || tick >= player.RefreshLampsAt)
        {
            console.LightButtons(false, lamps.Green, lamps.Blue, false);
            player.Lamps = lamps;
            player.RefreshLampsAt = tick + 30;
        }
    }

    public void Update()
    {
        var now = clock();
        var elapsed = now - lastMs;
        lastMs = now;
        // Returning from the cabinet pause screen must not fast-forward the room.
        remainder += elapsed > 250 ? StepMs : Math.Max(0, elapsed);
        while (remainder + 1e-8 >= StepMs)
        {
            Step();
            remainder -= StepMs;
        }
        PlayMusic();
    }

    /// <summary>The grotto's tune: faster once the crabs are angry, again for the Undertow, and soft between rooms.</summary>
    private void PlayMusic()
    {
        if (State != GameOverState.None || Hearts == 0 || Stage == Phase.Results && Room == Grotto.Rooms.Length - 1) return;
        var pace = Stage != Phase.Playing ? 0 : Whirlpool != null ? 2 : RoomTicks >= HurryAt ? 1 : 0;
        music.Play(BrinepopMusic.For(Room), pace, Stage is Phase.Intro or Phase.Results ? 0.4f : 0.6f);
    }

    private void Step()
    {
        if (State != GameOverState.None) return;
        tick++;
        TickEffects();
        // A big chain freezes the action for a beat; the effects keep moving.
        if (hitStop.Consume()) return;

        if (Stage == Phase.Intro)
        {
            if (--phaseTicks == 0) Stage = Phase.Playing;
            return;
        }
        if (Stage == Phase.Results)
        {
            if (--phaseTicks > 0) return;
            if (Hearts == 0) State = GameOverState.ScoreComplete;
            else if (Room == Grotto.Rooms.Length - 1)
                State = Mode == BrinepopMode.Coop ? GameOverState.TeamWins : GameOverState.Player1Wins;
            else { Room++; StartRoom(); }
            return;
        }

        foreach (var player in Players) MovePlayer(player);
        if (Stage == Phase.Playing)
        {
            Hurry();
            TickAmbience();
            MoveCrabs();
            AdvanceBubbles();
            TouchBubbles();
            ResolvePops();
            foreach (var player in Players)
            {
                if (player.Protection > 0) continue;
                var hitByCrab = Crabs.Any(c => !c.Trapped && Touching(player, c.X, c.Y, 4));
                var hitByUndertow = Whirlpool != null && Touching(player, Whirlpool.X, Whirlpool.Y, 4);
                if (!hitByCrab && !hitByUndertow) continue;
                Sfx.Play(Sfx.Hurt);
                ShatterPlayer(player);
                player.Respawn();
                // A lost heart sends the Undertow away and restarts the room's clock; angry crabs stay angry.
                SendUndertowAway();
                RoomTicks = 0;
                if (--Hearts == 0) { ShowResults(); return; }
            }
            if (Crabs.Count == 0 && Bubbles.All(b => b.PopIn < 0))
            {
                SendUndertowAway();
                // Leftover bubbles fizz away so the pearls are easy to reach.
                foreach (var b in Bubbles) Fizz(b);
                Bubbles.Clear();
                AwardSpeedBonus();
                Sfx.Play(Sfx.Clear);
                Stage = Phase.Pickup;
                phaseTicks = 60;
            }
        }
        else if (--phaseTicks == 0) ShowResults();
        CollectPearls();
    }

    private void MovePlayer(Axolotl p)
    {
        if (p.Protection > 0) p.Protection--;
        if (p.Cooldown > 0) p.Cooldown--;
        if (p.PuffTicks > 0) p.PuffTicks--;
        if (p.Walk != 0) p.Facing = p.Walk;
        var inWall = p.Y < Grotto.Top || p.Y > Grotto.Bottom;
        p.X = Slide(p.X, 1.1f * p.Walk, inWall);
        if (p.Jump && p.Grounded)
        {
            p.SpeedY = -3.2f * p.Gravity;
            Sfx.Play(Sfx.Jump, 0.8f);
        }
        p.Jump = false;
        p.Y = Fall(p.X, p.Y, ref p.SpeedY, p.Gravity, Grotto.PlayerFeet, out p.Grounded);
        if (p.TrailTicks > 0)
        {
            p.TrailTicks--;
            trails.Add((int)MathF.Round(p.X) - 2, (int)MathF.Round(p.Y) - 3, 5, 7, PlayerColor(p), 6);
        }
        if (p.Blow && p.Cooldown == 0 && Stage == Phase.Playing && !inWall && Bubbles.Count < MaxBubbles)
        {
            Bubbles.Add(new Bubble(p));
            Sfx.PlayVaried(BrinepopSounds.Blow);
            p.Cooldown = 9;
            p.PuffTicks = 5;
        }
        p.Blow = false;
    }

    // Sideways move; inside the floor or ceiling the only way on is straight through the gap.
    private float Slide(float x, float dx, bool inWall)
    {
        var gap = Here.Gap;
        return inWall ? Math.Clamp(x + dx, gap.Left + 2, gap.Right - 2) : Math.Clamp(x + dx, 3, 60);
    }

    // One tick of gravity for anything that walks: lands on shelves (from its own side),
    // stops at the floor or ceiling except over the gap, and wraps round off-screen.
    private float Fall(float x, float y, ref float speedY, int gravity, int feet, out bool grounded)
    {
        speedY = Math.Clamp(speedY + 0.32f * gravity, -3.5f, 3.5f);
        var next = y + speedY;
        grounded = false;
        if (speedY * gravity >= 0)
        {
            foreach (var shelf in Here.Shelves)
            {
                if (x + 2 < shelf.Left || x - 2 > shelf.Right) continue;
                var landing = Grotto.Landing(shelf, gravity, feet);
                if ((y - landing) * gravity <= 0 && (next - landing) * gravity >= 0)
                {
                    next = landing;
                    grounded = true;
                }
            }
        }
        int top = Grotto.FloorLanding(-1, feet), bottom = Grotto.FloorLanding(1, feet);
        if (!Here.Gap.Fits(x) && (next <= top || next >= bottom))
        {
            grounded = gravity > 0 ? next >= bottom : next <= top;
            next = Math.Clamp(next, top, bottom);
            speedY = 0;
        }
        if (grounded) speedY = 0;
        if (next > Grotto.WrapBelow) next -= Grotto.WrapBelow - Grotto.WrapAbove;
        else if (next < Grotto.WrapAbove) next += Grotto.WrapBelow - Grotto.WrapAbove;
        return next;
    }

    // Is there something to stand on at x, level with a body standing at y?
    private bool Supported(float x, float y, int gravity, int feet)
    {
        if (Math.Abs(y - Grotto.FloorLanding(gravity, feet)) < 0.01f && !Here.Gap.Fits(x)) return true;
        return Here.Shelves.Any(s => x + 2 >= s.Left && x - 2 <= s.Right && Math.Abs(y - Grotto.Landing(s, gravity, feet)) < 0.01f);
    }

    private Axolotl Nearest(float x, float y) =>
        Players.MinBy(p => Math.Abs(p.X - x) + Math.Abs(p.Y - y))!;

    // Crabs hunt: every second or so each turns toward the nearest axolotl, hops up a shelf when
    // it is above, steps off an edge when it is below, and otherwise turns back at edges.
    private void MoveCrabs()
    {
        var chase = Math.Min(0.9, 0.45 + 0.025 * Room);
        foreach (var c in Crabs)
        {
            if (c.Trapped) continue;
            if (c.JumpCooldown > 0) c.JumpCooldown--;
            var target = Nearest(c.X, c.Y);
            // How far the target is "above" the crab, measured in the crab's own up.
            var rise = (c.Y - target.Y) * c.Gravity;
            if (c.Grounded && --c.ThinkIn <= 0)
            {
                c.ThinkIn = (c.Angry ? 15 : 30) + rng.Next(30);
                if (c.Angry || rng.NextDouble() < chase) c.Direction = target.X >= c.X ? 1 : -1;
                if (rise > 8 && Math.Abs(target.X - c.X) < 20 && c.JumpCooldown == 0 && rng.NextDouble() < (c.Angry ? 0.8 : 0.5))
                {
                    c.SpeedY = -3.2f * c.Gravity;
                    c.JumpCooldown = 45;
                }
            }
            // At an edge: step off toward a target below, otherwise turn back.
            if (c.Grounded && !Supported(c.X + 3 * c.Direction, c.Y, c.Gravity, Grotto.CrabFeet) && rise > -6)
                c.Direction = -c.Direction;
            var speed = Math.Min(1f, (0.3f + 0.025f * Room) * (c.Angry ? 1.8f : 1f));
            int top = Grotto.FloorLanding(-1, Grotto.CrabFeet), bottom = Grotto.FloorLanding(1, Grotto.CrabFeet);
            var x = Slide(c.X, speed * c.Direction, c.Y < top || c.Y > bottom);
            if (x is <= 3 or >= 60) c.Direction = x <= 3 ? 1 : -1;
            c.X = x;
            c.Y = Fall(c.X, c.Y, ref c.SpeedY, c.Gravity, Grotto.CrabFeet, out c.Grounded);
        }
    }

    // Dawdle and every crab gets angry; dawdle longer and the Undertow comes for you.
    private void Hurry()
    {
        RoomTicks++;
        if (hurryBanner > 0) hurryBanner--;
        if (RoomTicks == HurryAt)
        {
            foreach (var c in Crabs) c.Angry = true;
            Sfx.Play(Sfx.Alarm);
            hurryBanner = 60;
        }
        if (RoomTicks == HurryAt + UndertowDelay && Whirlpool == null)
        {
            // It rises from whichever corner is furthest from the nearest axolotl.
            var corners = new[] { (X: 3f, Y: 3f), (X: 60f, Y: 3f), (X: 3f, Y: 60f), (X: 60f, Y: 60f) };
            var spot = corners.MaxBy(c => Players.Min(p => Math.Abs(p.X - c.X) + Math.Abs(p.Y - c.Y)));
            Whirlpool = new Undertow(spot.X, spot.Y);
            Sfx.Play(BrinepopSounds.Swirl);
            rings.Add(new Ring(spot.X, spot.Y, 1.2f, 10) { Color = UndertowBlue, AltColor = Color.White });
        }
        if (Whirlpool is not { } w) return;
        w.Age++;
        var prey = Nearest(w.X, w.Y);
        var dx = prey.X - w.X;
        var dy = prey.Y - w.Y;
        var length = MathF.Max(0.01f, MathF.Sqrt(dx * dx + dy * dy));
        var pace = MathF.Min(0.9f, 0.35f + w.Age * 0.0015f);
        w.X += dx / length * pace;
        w.Y += dy / length * pace;
    }

    private void SendUndertowAway()
    {
        if (Whirlpool is { } w) foam.Burst(w.X - 3, w.Y - 3, 7, 7, UndertowBlue, 16);
        Whirlpool = null;
    }

    private void AdvanceBubbles()
    {
        for (var i = Bubbles.Count - 1; i >= 0; i--)
        {
            var b = Bubbles[i];
            if (b.PopIn >= 0) continue;
            b.Age++;
            if (b.Flash > 0) b.Flash--;
            b.ClearedShooter |= !Touching(b.Owner, b.X, b.Y, 5);
            if (!b.Floating)
            {
                b.X = Math.Clamp(b.X + b.Direction * 1.35f, 3, 60);
                var caught = Crabs.Find(c => !c.Trapped && Math.Abs(c.X - b.X) <= 4 && Math.Abs(c.Y - b.Y) <= 4);
                if (caught != null)
                {
                    caught.Trapped = true;
                    Sfx.PlayVaried(BrinepopSounds.Trap);
                    b.Catch = caught;
                    rings.Add(new Ring(b.X, b.Y, 1f, 5) { Color = Foam, AltColor = Color.White });
                }
                // A bubble that reaches the wall stops there and starts to float.
                else if (b.X is 3 or 60) b.Age = Math.Max(b.Age, Bubble.ShotTicks + 1);
                continue;
            }
            // Floating bubbles drift toward the far seat with a slow sideways sway.
            b.Y = Math.Clamp(b.Y - 0.35f * b.Owner.Gravity, Grotto.Top, Grotto.Bottom);
            b.X = Math.Clamp(b.X + MathF.Sin((b.Age + i * 7) * 0.2f) * 0.15f, 3, 60);
            if (b.Catch != null)
            {
                if (++b.TrappedTicks < Bubble.HoldTicks) continue;
                b.Catch.BreakOut(b.X, b.Y);
                foam.Burst(b.X - 2, b.Y - 2, 5, 5, AngryPurple, 8);
                Fizz(b);
                Bubbles.RemoveAt(i);
            }
            else if (b.Age >= Bubble.EmptyLife)
            {
                Fizz(b);
                Bubbles.RemoveAt(i);
            }
        }
        // Floating bubbles nudge each other apart so a cluster spreads into a row.
        foreach (var a in Bubbles)
        foreach (var b in Bubbles)
        {
            if (a == b || !a.Floating || !b.Floating || a.PopIn >= 0 || b.PopIn >= 0) continue;
            if (Math.Abs(a.X - b.X) < 5 && Math.Abs(a.Y - b.Y) < 5)
                a.X = Math.Clamp(a.X + (a.X < b.X || (a.X == b.X && Bubbles.IndexOf(a) < Bubbles.IndexOf(b)) ? -0.25f : 0.25f), 3, 60);
        }
    }

    private void TouchBubbles()
    {
        foreach (var p in Players)
        {
            if (p.Y < Grotto.Top - 2 || p.Y > Grotto.Bottom + 2) continue;
            foreach (var b in Bubbles)
            {
                if (b.PopIn >= 0 || (p == b.Owner && !b.ClearedShooter)) continue;
                var across = Math.Abs(p.X - b.X);
                // How far the bubble sits below this player's feet, in the player's own "down".
                var under = (b.Y - p.Y) * p.Gravity;
                if (across <= 4 && under is >= 3 and <= 7 && p.SpeedY * p.Gravity > 0 && p.HoldingJump)
                {
                    p.SpeedY = -3.4f * p.Gravity;
                    p.Grounded = false;
                    b.Flash = 4;
                    p.TrailTicks = 8;
                    Sfx.PlayVaried(Sfx.Bounce, 0.9f);
                    rings.Add(new Ring(b.X, b.Y, 0.8f, 4) { Color = Foam, AltColor = Color.White });
                    break;
                }
                if (across <= 4 && Math.Abs(p.Y - b.Y) <= 4)
                {
                    b.PopIn = 0;
                    b.Chain = new Chain(p);
                }
            }
        }
    }

    private void ResolvePops()
    {
        // Each wave bursts now and lights its neighbours to burst a few ticks later, so a chain ripples.
        var bursting = Bubbles.Where(b => b.PopIn == 0).ToList();
        foreach (var b in Bubbles) if (b.PopIn > 0) b.PopIn--;
        foreach (var b in bursting) Burst(b);
    }

    private void Burst(Bubble b)
    {
        Bubbles.Remove(b);
        var chain = b.Chain!;
        Sfx.Play(BrinepopSounds.Pop, 1, 1 + 0.08f * Math.Min(chain.Crabs, 8));
        // The bubble's own rim flies apart, pixel by pixel.
        PopRim(b.X, b.Y, b.Floating ? 3 : 2, 0.7f, Foam, 9);
        rings.Add(new Ring(b.X, b.Y, 1.4f, 6) { Color = ColorFx.Dim(Foam, 0.5f), AltColor = Foam });
        if (b.Catch != null)
        {
            Crabs.Remove(b.Catch);
            var value = Math.Min(3200, 100 << chain.Crabs);
            chain.Crabs++;
            Pearls.Add(new Pearl(b.X, b.Y, value));
            foam.Burst(b.X - 2, b.Y - 1, 5, 3, CrabRed, 6);
            if (chain.Crabs > 1)
            {
                Sfx.Play(Sfx.Combo, 1, 1 + 0.07f * Math.Min(chain.Crabs - 2, 6));
                Note(chain.Popper, "X" + (1 << (chain.Crabs - 1)), b.X, b.Y, Gold);
                shake.Start(4 + 2 * chain.Crabs, chain.Crabs >= 4 ? 2 : 1);
                Edge(Gold, 6 + 2 * chain.Crabs);
            }
            if (chain.Crabs >= 3) hitStop.Trigger(3);
        }
        foreach (var o in Bubbles)
        {
            if (o.PopIn >= 0 || Math.Abs(o.X - b.X) > ChainReach || Math.Abs(o.Y - b.Y) > ChainReach) continue;
            o.PopIn = 3;
            o.Chain = chain;
        }
    }

    // An expired bubble just sags apart, slowly and dimly.
    private void Fizz(Bubble b) => PopRim(b.X, b.Y, b.Floating ? 3 : 2, 0.25f, ColorFx.Dim(Foam, 0.45f), 8);

    private static bool Touching(Axolotl p, float x, float y, int reach) =>
        Math.Abs(p.X - x) <= reach && Math.Abs(p.Y - y) <= reach;

    private void CollectPearls()
    {
        for (var i = Pearls.Count - 1; i >= 0; i--)
        {
            var pearl = Pearls[i];
            pearl.Age++;
            var collector = pearl.Age >= 5 ? Players.FirstOrDefault(p => Touching(p, pearl.X, pearl.Y, 5)) : null;
            if (collector != null)
            {
                AddScore(pearl.Value);
                Sfx.Play(Sfx.Coin, 0.8f, 1 + 0.05f * Math.Min(pearl.Value / 100, 8));
                Note(collector, "+" + pearl.Value, pearl.X, pearl.Y, Color.White);
                // Gold flies off the pearl into this seat's score readout.
                var (toX, toY) = ScoreSpot(collector);
                foam.Fling(pearl.X, pearl.Y, toX, toY, Gold, 5, spread: 3, altColor: Color.White);
                Pearls.RemoveAt(i);
            }
            else if (pearl.Age >= Pearl.Life) Pearls.RemoveAt(i);
        }
    }

    // Score text shows the right way up for whoever earned it.
    private void Note(Axolotl who, string text, float x, float y, Color color)
    {
        if (who.Gravity > 0) notes[0].Add(text, x, y - 9, color);
        else notes[1].Add(text, 63 - x, 63 - y - 9, color);
    }

    private void ShowResults()
    {
        Stage = Phase.Results;
        phaseTicks = 75;
    }
}
