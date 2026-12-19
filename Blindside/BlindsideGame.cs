using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Display;
using Core.Effects;
using Core.Sounds;

namespace Blindside;

/// <summary>
/// Lights-out tag for two robots in a generated maze. The only light is what the robots and their
/// gadgets carry: you see the other robot's flashlight sweep the walls before you see the robot,
/// its eyes only when it faces you, and nothing at all when it switches its light off. One tag
/// scores; first to five wins. Player 1 sees the bottom half of the panel, player 2 the top half,
/// turned to face them. Speeds come from a clock, not from how long a frame takes.
///
/// Green tags (hold to keep firing), Yellow switches your flashlight, Red uses the gadget you're
/// carrying, Blue held turns the stick into a sidestep.
///
/// A storm rolls overhead: every 10-18 seconds lightning cracks across the ceiling and, for half
/// a second, lights the whole maze, so no robot is hidden. A faint flicker gives a second's warning.
/// </summary>
public sealed class BlindsideGame : IDuoPlayableGameElement, IOwnButtonLights, IClockTimed, IHoldYellowToPause
{
    public const int TickRate = 30;
    public const double Step = 1.0 / TickRate;
    public const int WinningScore = 5;
    public const double MoveSpeed = 2.6, TurnSpeed = 2.7;
    public const double Reload = 0.5, RespawnDelay = 2.5, SpawnShield = 1.5, CountdownTime = 3;
    private const double Radius = 0.22, Personal = 0.5;
    private const double Assist = 0.13;     // radians either side of the crosshair a tag still lands
    private const double TagRange = 9;
    private const double HitStopTime = 0.15, CelebrationTime = 3;
    private static readonly Gadget[] Gadgets = { Gadget.Sonar, Gadget.Flare, Gadget.Decoy, Gadget.Static };
    public const double StaticTime = 2.5, StaticReach = 3.5;

    private readonly Func<double> milliseconds;
    private readonly Random rng;
    private readonly Renderer renderer = new();
    // The storm has its own dice, so mazes and pads come out the same with or without it.
    private readonly Random stormRng;
    private double nextStrike;
    private double previous, accumulated;

    public BlindsideGame() : this(() => Stopwatch.GetTimestamp() * (1000.0 / Stopwatch.Frequency), Environment.TickCount) { }

    public BlindsideGame(Func<double> milliseconds, int seed)
    {
        this.milliseconds = milliseconds;
        previous = milliseconds();
        rng = new Random(seed);
        stormRng = new Random(seed ^ 0x5717);
        nextStrike = 8 + stormRng.NextDouble() * 6;
        Maze = new Maze(rng);
        Light = new Lighting(Maze);
        Players = new[] { new Player(0), new Player(1) };
        for (int i = 0; i < 2; i++)
        {
            var (x, y) = Maze.Spawns[i];
            Players[i].Place(x + 0.5, y + 0.5, Maze.OpenFacing(x, y));
        }
        Pads = Maze.PadSpots.Select((p, i) => new Pad(p.X + 0.5, p.Y + 0.5, Gadgets[i % Gadgets.Length])).ToList();
        Countdown = CountdownTime;
        Relight();
    }

    public Maze Maze { get; }
    public Player[] Players { get; }
    public List<Pad> Pads { get; }
    public GameOverState State { get; private set; }
    public double Clock { get; private set; }
    public double Countdown { get; private set; }
    public double HitStop { get; private set; }
    public Player? Winner { get; private set; }
    internal double CelebrationLeft { get; private set; } = -1;
    internal Lighting Light { get; }
    internal readonly List<Flare> Flares = new();
    internal readonly List<Decoy> Decoys = new();
    internal readonly List<Particle> Particles = new();

    /// <summary>Lightning now and then lights the whole maze. On by default.</summary>
    public bool Storm { get; set; } = true;

    /// <summary>The bolt crossing the ceiling, drawn in view coordinates (x 0-63, y from the top).</summary>
    internal Lightning? Bolt { get; private set; }

    /// <summary>Light the storm adds everywhere this tick, 0 to about 1.</summary>
    public double StormLight { get; private set; }

    /// <summary>Seconds of play until the next strike.</summary>
    public double NextStrike => nextStrike;

    internal bool Playing => Countdown <= 0 && Winner == null;

    public void HandleInput(IPlayerConsole console) => Read(Players[0], console);

    // Player 2's controls are first person too, so their stick needs no flipping: up is always forward.
    public void Handle2PInput(IPlayerConsole console) => Read(Players[1], console);

    private void Read(Player p, IPlayerConsole console)
    {
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        p.Forward = (stick.IsUp() ? 1 : 0) - (stick.IsDown() ? 1 : 0);
        p.Turn = (stick.IsRight() ? 1 : 0) - (stick.IsLeft() ? 1 : 0);
        p.Strafing = (buttons & Buttons.Blue) != 0;
        p.Trigger = (buttons & Buttons.Green) != 0;
        p.TorchButton = (buttons & Buttons.Yellow) != 0;
        p.GadgetButton = (buttons & Buttons.Red) != 0;

        // A button is lit when pressing it does something. A gadget just picked up blinks Red.
        bool live = !p.Dead && Winner == null;
        bool blink = p.NewGadget > 0 && (int)(Clock * 6) % 2 == 0;
        var lights = (
            Red: live && p.Gadget != Gadget.None && !blink,
            Green: live && Playing && p.Cooldown <= 0,
            Blue: live && Playing,
            Yellow: live && p.TorchOn);
        if (p.Lights != lights)
        {
            console.LightButtons(lights.Red, lights.Green, lights.Blue, lights.Yellow);
            p.Lights = lights;
        }
    }

    public void Update()
    {
        const double stepMs = 1000.0 / TickRate;
        double now = milliseconds();
        double elapsed = now - previous;
        previous = now;
        if (elapsed > 250) // The runner stops calling Update on the pause screen.
        {
            elapsed = stepMs;
            foreach (var p in Players) p.Lights = null;
        }
        accumulated += Math.Max(0, elapsed);
        while (accumulated + 0.000001 >= stepMs && State == GameOverState.None)
        {
            accumulated -= stepMs;
            Tick();
        }
    }

    private void Tick()
    {
        // A tag freezes everything for a moment so it lands.
        if (HitStop > 0)
        {
            HitStop -= Step;
            return;
        }

        Clock += Step;
        foreach (var p in Players) p.Countdown(Step);

        if (Countdown > 0)
        {
            Countdown -= Step;
            foreach (var p in Players) Edges(p); // swallow presses made during the countdown
            Relight();
            return;
        }

        if (Winner != null)
        {
            CelebrationLeft -= Step;
            if ((int)(Clock * 30) % 5 == 0) Firework(Winner);
            MoveParticles();
            if (CelebrationLeft < 0) State = Winner.Index == 0 ? GameOverState.Player1Wins : GameOverState.Player2Wins;
            Weather(false);
            Relight();
            return;
        }

        foreach (var p in Players)
        {
            if (p.Dead)
            {
                p.RespawnIn -= Step;
                if (p.RespawnIn <= 0) Respawn(p);
                Edges(p);
                continue;
            }
            Move(p, Other(p));
            Act(p);
        }

        foreach (var pad in Pads)
            if (pad.Wait > 0 && (pad.Wait -= Step) <= 0)
                pad.Kind = Gadgets[rng.Next(Gadgets.Length)];
        Discharge();
        MoveFlares();
        MoveDecoys();
        MoveParticles();
        Weather(Storm);
        Relight();
    }

    // The storm: a running bolt fades, a second's faint flicker warns of the next, then it strikes.
    private void Weather(bool newStrikes)
    {
        StormLight = 0;
        if (Bolt != null)
        {
            Bolt.Update();
            if (Bolt.Active) StormLight = 0.9 * Bolt.Brightness;
            else Bolt = null;
        }
        if (!newStrikes) return;
        nextStrike -= Step;
        if (nextStrike is > 0 and < 1 && stormRng.Next(7) == 0) StormLight = Math.Max(StormLight, 0.14);
        if (nextStrike <= 0) StrikeNow();
    }

    /// <summary>Lightning strikes now; the next comes 10-18 seconds later.</summary>
    internal void StrikeNow()
    {
        nextStrike = 10 + stormRng.NextDouble() * 8;
        // Near the middle, where a corridor's strip of ceiling is.
        int x0 = stormRng.Next(22, 43), x1 = x0 + stormRng.Next(5, 13) * (stormRng.Next(2) == 0 ? -1 : 1);
        Bolt = new Lightning(x0, 1, x1, 11, stormRng.Next())
        {
            Life = 16, Forks = 3, Roughness = 0.3f, GlowColor = Color.FromArgb(120, 150, 255),
        };
        StormLight = 0.9;
        Sfx.Play(BlindsideSounds.Thunder, 0.8f);
        foreach (var p in Players) p.Shake = Math.Max(p.Shake, 0.2);
    }

    // Which buttons went down since last tick, so a press acts once.
    private static (bool Fire, bool Torch, bool Gadget) Edges(Player p)
    {
        var edges = (p.Trigger && !p.TriggerWas, p.TorchButton && !p.TorchWas, p.GadgetButton && !p.GadgetWas);
        p.TriggerWas = p.Trigger;
        p.TorchWas = p.TorchButton;
        p.GadgetWas = p.GadgetButton;
        return edges;
    }

    private Player Other(Player p) => Players[1 - p.Index];

    private void Move(Player p, Player other)
    {
        // Turning eases in and out, and slows while the crosshair is over the other robot so it's
        // easier to line up a tag with a joystick.
        double wantSpin = p.Strafing ? 0 : p.Turn * TurnSpeed;
        if (wantSpin != 0 && OnTarget(p, other, 0.18)) wantSpin *= 0.45;
        p.Spin += (wantSpin - p.Spin) * Math.Min(1, 16 * Step);
        p.Angle += p.Spin * Step;

        int side = p.Strafing ? p.Turn : 0;
        double c = Math.Cos(p.Angle), s = Math.Sin(p.Angle);
        double wx = c * p.Forward - s * side, wy = s * p.Forward + c * side;
        double len = Math.Sqrt(wx * wx + wy * wy);
        if (len > 1)
        {
            wx /= len;
            wy /= len;
        }
        p.Vx += (wx * MoveSpeed - p.Vx) * Math.Min(1, 12 * Step);
        p.Vy += (wy * MoveSpeed - p.Vy) * Math.Min(1, 12 * Step);
        double oldX = p.X, oldY = p.Y;
        Slide(p, p.Vx * Step, p.Vy * Step);
        if (!other.Dead && Distance(p.X, p.Y, other.X, other.Y) < Personal)
        {
            p.X = oldX;
            p.Y = oldY;
            p.Vx = p.Vy = 0;
        }
        double moved = Distance(oldX, oldY, p.X, p.Y);
        p.WalkPhase += moved * 7;

        foreach (var pad in Pads)
        {
            if (!pad.Ready || p.Gadget != Gadget.None || Distance(p.X, p.Y, pad.X, pad.Y) > 0.55) continue;
            p.Gadget = pad.Kind;
            p.NewGadget = 2;
            Sfx.Play(Sfx.Pickup);
            pad.Wait = 12;
            Burst(pad.X, pad.Y, 0.35, GadgetColor(pad.Kind), 14, 1.2);
        }
    }

    // Move along each axis separately so robots slide along walls instead of sticking.
    private void Slide(Player p, double dx, double dy)
    {
        double nx = p.X + dx, ex = Math.Sign(dx) * Radius;
        if (!Maze.IsWall(nx + ex, p.Y - Radius) && !Maze.IsWall(nx + ex, p.Y + Radius)) p.X = nx;
        else p.Vx = 0;
        double ny = p.Y + dy, ey = Math.Sign(dy) * Radius;
        if (!Maze.IsWall(p.X - Radius, ny + ey) && !Maze.IsWall(p.X + Radius, ny + ey)) p.Y = ny;
        else p.Vy = 0;
    }

    private void Act(Player p)
    {
        var (_, torch, gadget) = Edges(p);
        if (torch)
        {
            p.TorchOn = !p.TorchOn;
            Sfx.Play(Sfx.Click);
            Burst(p.X + Math.Cos(p.Angle) * 0.3, p.Y + Math.Sin(p.Angle) * 0.3, 0.5, Color.FromArgb(255, 236, 150), 4, 0.4);
        }
        if (gadget && p.Gadget != Gadget.None) UseGadget(p);
        if (p.Trigger && p.Cooldown <= 0) Fire(p);
    }

    /// <summary>Whether a tag fired now would land on the other robot.</summary>
    internal bool OnTargetFor(Player p) => OnTarget(p, Other(p), Assist);

    private bool OnTarget(Player p, Player target, double cone)
    {
        if (target.Dead) return false;
        double d = Distance(p.X, p.Y, target.X, target.Y);
        if (d > TagRange) return false;
        double off = Math.Abs(AngleDiff(p.Angle, Math.Atan2(target.Y - p.Y, target.X - p.X)));
        return off < Math.Max(cone, Math.Atan2(0.3, d) + 0.02) && LineOfSight(p.X, p.Y, target.X, target.Y);
    }

    private void Fire(Player p)
    {
        p.Cooldown = Reload;
        p.Flash = 0.12;
        Sfx.PlayVaried(BlindsideSounds.Tag, 0.7f);
        var other = Other(p);
        var color = PlayerColor(p.Index);

        // Nearest thing in reach of the crosshair: the other robot or one of its decoys.
        double best = double.MaxValue;
        Player? hitPlayer = null;
        Decoy? hitDecoy = null;
        if (other.Protected <= 0 && OnTarget(p, other, Assist))
        {
            best = Distance(p.X, p.Y, other.X, other.Y);
            hitPlayer = other;
        }
        foreach (var decoy in Decoys)
        {
            if (decoy.Owner == p.Index) continue;
            double d = Distance(p.X, p.Y, decoy.X, decoy.Y);
            double off = Math.Abs(AngleDiff(p.Angle, Math.Atan2(decoy.Y - p.Y, decoy.X - p.X)));
            if (d < best && d < TagRange && off < Math.Max(Assist, Math.Atan2(0.3, d) + 0.02) && LineOfSight(p.X, p.Y, decoy.X, decoy.Y))
            {
                best = d;
                hitDecoy = decoy;
                hitPlayer = null;
            }
        }

        if (hitPlayer != null) Aim(p, hitPlayer.X, hitPlayer.Y, 0.45);
        else if (hitDecoy != null) Aim(p, hitDecoy.X, hitDecoy.Y, 0.45);
        else
        {
            // A miss still zaps the wall it hits, with sparks.
            var (wx, wy) = WallAhead(p);
            Aim(p, wx, wy, 0.5);
            Burst(wx - Math.Cos(p.Angle) * 0.05, wy - Math.Sin(p.Angle) * 0.05, 0.5, color, 6, 0.8);
            return;
        }

        if (hitDecoy != null)
        {
            Decoys.Remove(hitDecoy);
            Sfx.Play(Sfx.Break, 0.8f);
            Burst(hitDecoy.X, hitDecoy.Y, 0.45, Color.FromArgb(150, 150, 170), 18, 1.4);
            return;
        }

        // Tagged.
        var victim = hitPlayer!;
        victim.Dead = true;
        Sfx.Play(Sfx.Explosion, 0.8f);
        Sfx.Play(Sfx.Score, 0.6f);
        victim.RespawnIn = RespawnDelay;
        victim.TorchOn = true;
        victim.Gadget = Gadget.None;
        p.Tags++;
        p.ScoreFlash = 0.8;
        p.Shake = 0.3;
        HitStop = HitStopTime;
        Burst(victim.X, victim.Y, 0.45, PlayerColor(victim.Index), 26, 2.2);
        Burst(victim.X, victim.Y, 0.45, Color.White, 10, 1.6);
        if (p.Tags >= WinningScore)
        {
            Winner = p;
            CelebrationLeft = CelebrationTime;
        }
    }

    private void Aim(Player p, double x, double y, double z)
    {
        p.TracerX = x;
        p.TracerY = y;
        p.TracerZ = z;
        p.TracerLife = 0.1;
    }

    private (double X, double Y) WallAhead(Player p)
    {
        double c = Math.Cos(p.Angle), s = Math.Sin(p.Angle), x = p.X, y = p.Y;
        for (int i = 0; i < 300 && !Maze.IsWall(x, y); i++)
        {
            x += c * 0.05;
            y += s * 0.05;
        }
        return (x, y);
    }

    private void UseGadget(Player p)
    {
        var other = Other(p);
        switch (p.Gadget)
        {
            case Gadget.Sonar:
                p.SonarSees = 3;
                p.SonarRing = 0.6;
                Sfx.Play(BlindsideSounds.Sonar);
                other.Warned = 1.5;
                break;
            case Gadget.Flare:
                Sfx.Play(Sfx.Launch, 0.7f);
                Flares.Add(new Flare
                {
                    X = p.X + Math.Cos(p.Angle) * 0.3, Y = p.Y + Math.Sin(p.Angle) * 0.3,
                    Vx = Math.Cos(p.Angle) * 5, Vy = Math.Sin(p.Angle) * 5, Life = 10, Rolling = 0.9,
                });
                break;
            case Gadget.Decoy:
                Sfx.Play(Sfx.Spawn, 0.7f);
                Decoys.Add(new Decoy { X = p.X, Y = p.Y, Angle = p.Angle, Life = 8, Owner = p.Index });
                break;
            case Gadget.Static:
                p.Charge = StaticTime;
                Sfx.Play(Sfx.Zap, 0.8f);
                p.Shake = Math.Max(p.Shake, 0.12);
                Burst(p.X, p.Y, 0.5, GadgetColor(Gadget.Static), 12, 1.6);
                break;
        }
        p.Gadget = Gadget.None;
        p.NewGadget = 0;
    }

    // Static: the charged robot crackles, and a bolt snaps onto the other robot while it's in reach
    // and in sight. The lightning is drawn by each view; here it only steps on. It uses the storm's
    // dice, so mazes and pads come out the same either way.
    private void Discharge()
    {
        foreach (var p in Players)
        {
            if (p.Dead || p.Charge <= 0)
            {
                if (p.Dead) p.Charge = 0;
                p.SelfCrackle = p.SeenCrackle = null;
                p.Zapping = false;
                continue;
            }
            p.SelfCrackle ??= new RadialLightning(32, 32, 15, 6, stormRng.Next()) { Forks = 2 };
            p.SeenCrackle ??= new RadialLightning(32, 32, 9, 6, stormRng.Next()) { Forks = 1 };
            p.SelfCrackle.Update();
            p.SeenCrackle.Update();
            var o = Other(p);
            bool zap = !o.Dead && Distance(p.X, p.Y, o.X, o.Y) <= StaticReach && LineOfSight(p.X, p.Y, o.X, o.Y);
            if (zap && !p.Zapping)
            {
                o.Shake = Math.Max(o.Shake, 0.15);
                Sfx.Play(Sfx.Zap, 0.7f, 1.2f);
                o.Warned = Math.Max(o.Warned, 1);
                Burst(o.X, o.Y, 0.5, GadgetColor(Gadget.Static), 10, 1.2);
            }
            p.Zapping = zap;
        }
    }

    private void Respawn(Player p)
    {
        var other = Other(p);
        var from = Maze.DistancesFrom((int)other.X, (int)other.Y);
        (int X, int Y) best = Maze.Spawns[p.Index];
        double bestScore = double.MinValue;
        // Far from the other robot, with a little randomness so spawns aren't predictable.
        foreach (var t in Maze.OpenTiles())
        {
            double score = from[t.X, t.Y] + rng.NextDouble() * 4;
            if (score > bestScore)
            {
                bestScore = score;
                best = t;
            }
        }
        p.Place(best.X + 0.5, best.Y + 0.5, Maze.OpenFacing(best.X, best.Y));
        p.Protected = SpawnShield;
        p.Reboot = 0.5;
        Sfx.Play(Sfx.Teleport, 0.6f);
        // Catch-up: two tags behind, you come back carrying something.
        if (p.Tags + 2 <= other.Tags && p.Gadget == Gadget.None)
        {
            p.Gadget = Gadgets[rng.Next(Gadgets.Length)];
            p.NewGadget = 2;
        }
    }

    private void MoveFlares()
    {
        foreach (var f in Flares)
        {
            f.Life -= Step;
            if (f.Rolling > 0)
            {
                f.Rolling -= Step;
                double nx = f.X + f.Vx * Step, ny = f.Y + f.Vy * Step;
                if (Maze.IsWall(nx, f.Y)) f.Vx = -f.Vx * 0.6;
                else f.X = nx;
                if (Maze.IsWall(f.X, ny)) f.Vy = -f.Vy * 0.6;
                else f.Y = ny;
                f.Vx *= 0.93;
                f.Vy *= 0.93;
            }
            if (rng.NextDouble() < 0.5)
                Particles.Add(new Particle
                {
                    X = f.X, Y = f.Y, Z = 0.05, Vx = (rng.NextDouble() - 0.5) * 0.6, Vy = (rng.NextDouble() - 0.5) * 0.6,
                    Vz = 0.6 + rng.NextDouble() * 0.6, Life = 0.6, MaxLife = 0.6, Color = Color.FromArgb(255, 120 + rng.Next(100), 60),
                });
        }
        Flares.RemoveAll(f => f.Life <= 0);
    }

    private void MoveDecoys()
    {
        foreach (var d in Decoys)
        {
            d.Life -= Step;
            double c = Math.Cos(d.Angle), s = Math.Sin(d.Angle);
            if (Maze.IsWall(d.X + c * 0.45, d.Y + s * 0.45))
            {
                // Turn into an open corridor at random, preferring not to go straight back.
                int tx = (int)d.X, ty = (int)d.Y;
                var ways = new List<double>();
                foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                    if (Maze[tx + dx, ty + dy] == 0 && Math.Abs(AngleDiff(d.Angle, Math.Atan2(dy, dx))) < 3) ways.Add(Math.Atan2(dy, dx));
                d.X = tx + 0.5;
                d.Y = ty + 0.5;
                d.Angle = ways.Count > 0 ? ways[rng.Next(ways.Count)] : d.Angle + Math.PI;
                continue;
            }
            d.X += c * 1.8 * Step;
            d.Y += s * 1.8 * Step;
        }
        foreach (var d in Decoys.Where(d => d.Life <= 0)) Burst(d.X, d.Y, 0.45, Color.FromArgb(150, 150, 170), 10, 0.8);
        Decoys.RemoveAll(d => d.Life <= 0);
    }

    private void MoveParticles()
    {
        foreach (var q in Particles)
        {
            q.Life -= Step;
            if (q.Gravity) q.Vz -= 3.2 * Step;
            q.X += q.Vx * Step;
            q.Y += q.Vy * Step;
            q.Z += q.Vz * Step;
            if (q.Z < 0)
            {
                q.Z = 0;
                q.Vz = -q.Vz * 0.4;
                q.Vx *= 0.6;
                q.Vy *= 0.6;
            }
            if (Maze.IsWall(q.X, q.Y))
            {
                q.X -= q.Vx * Step;
                q.Y -= q.Vy * Step;
                q.Vx = -q.Vx * 0.4;
                q.Vy = -q.Vy * 0.4;
            }
        }
        Particles.RemoveAll(q => q.Life <= 0);
        if (Particles.Count > 300) Particles.RemoveRange(0, Particles.Count - 300);
    }

    private void Burst(double x, double y, double z, Color color, int count, double speed)
    {
        for (int i = 0; i < count; i++)
        {
            double a = rng.NextDouble() * 2 * Math.PI, v = speed * (0.3 + rng.NextDouble() * 0.7);
            double life = 0.5 + rng.NextDouble() * 0.7;
            Particles.Add(new Particle
            {
                X = x, Y = y, Z = z, Vx = Math.Cos(a) * v, Vy = Math.Sin(a) * v, Vz = 0.5 + rng.NextDouble() * speed,
                Life = life, MaxLife = life, Color = color, Gravity = true,
            });
        }
    }

    private void Firework(Player winner) =>
        Burst(winner.X + Math.Cos(winner.Angle) * 2 + rng.NextDouble() - 0.5, winner.Y + Math.Sin(winner.Angle) * 2 + rng.NextDouble() - 0.5,
            0.9, rng.Next(3) switch { 0 => PlayerColor(winner.Index), 1 => Color.White, _ => Color.FromArgb(255, 220, 90) }, 16, 1.5);

    // Rebuild the light map: each robot's flashlight and muzzle flash, then the shared lights.
    private void Relight()
    {
        Light.Clear();
        foreach (var p in Players)
        {
            if (p.Dead) continue;
            if (p.TorchOn) Light.Cone(p.Index, p.X, p.Y, p.Angle, Torch.Range, 1);
            if (p.Flash > 0) Light.Omni(p.Index, p.X, p.Y, 3.2, 1.3 * p.Flash / 0.12);
            // Static lights the walls round you for everyone: you find them, but they see you.
            if (p.Charge > 0) Light.Omni(Lighting.Shared, p.X, p.Y, 3.4, 0.55 + 0.45 * Math.Abs(Math.Sin(Clock * 41 + p.Index)));
        }
        foreach (var f in Flares)
            Light.Omni(Lighting.Shared, f.X, f.Y, 4.2, (0.75 + 0.25 * Math.Sin(Clock * 23 + f.X * 7)) * Math.Min(1, f.Life / 1.5));
        foreach (var d in Decoys) Light.Cone(Lighting.Shared, d.X, d.Y, d.Angle, Torch.Range, 0.9);
        foreach (var pad in Pads)
            if (pad.Ready) Light.Omni(Lighting.Shared, pad.X, pad.Y, 1.4, 0.3 + 0.1 * Math.Sin(Clock * 4));
    }

    public bool LineOfSight(double ax, double ay, double bx, double by)
    {
        double dx = bx - ax, dy = by - ay;
        int n = (int)Math.Ceiling(Math.Sqrt(dx * dx + dy * dy) * 5);
        for (int i = 1; i < n; i++)
            if (Maze.IsWall(ax + dx * i / n, ay + dy * i / n)) return false;
        return true;
    }

    public static double Distance(double ax, double ay, double bx, double by) => Math.Sqrt((ax - bx) * (ax - bx) + (ay - by) * (ay - by));

    public static double AngleDiff(double from, double to)
    {
        double d = (to - from) % (2 * Math.PI);
        if (d > Math.PI) d -= 2 * Math.PI;
        if (d < -Math.PI) d += 2 * Math.PI;
        return d;
    }

    public static Color PlayerColor(int index) => index == 0 ? Color.FromArgb(54, 214, 231) : Color.FromArgb(255, 79, 160);

    public static Color GadgetColor(Gadget g) => g switch
    {
        Gadget.Sonar => Color.FromArgb(92, 255, 138),
        Gadget.Flare => Color.FromArgb(255, 110, 50),
        Gadget.Decoy => Color.FromArgb(185, 140, 255),
        Gadget.Static => Color.FromArgb(90, 140, 255),
        _ => Color.Black,
    };

    public void Draw(IDisplay display)
    {
        renderer.Draw(display, this, Players[0], Players[1]);
        renderer.Draw(new RotatedDisplay(display), this, Players[1], Players[0]);
    }
}
