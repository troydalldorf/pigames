using Core.Sounds;

namespace Hearthstead.Bits;

public enum RoundPhase { Intro, Play, Half, Done }

public sealed class Shot
{
    public int Owner;
    public double X, Y, Z, Vx, Vy, Vz, Life;
}

public sealed class Bit
{
    public double X, Y, Z, Vx, Vy, Vz, Life;
    public Rgb Color;
}

public sealed class Gloamer
{
    public double X, Y, Z, Chew, KickX, KickZ, Flash, Phase;
    public int Hp = 2;
    public bool Lit;
}

/// <summary>
/// One game on one island: Gold Rush, Paintball, Hide and Seek or Night Raid. Moves in fixed steps
/// (<see cref="Dt"/>). Everything both games share lives here; each game's own rules are in a partial file.
/// </summary>
public sealed partial class Round
{
    public const double Dt = 1 / 60.0, IntroSeconds = 5;
    public static readonly Rgb[] Colors = { new(255, 132, 40), new(60, 220, 240) };
    public static readonly Rgb White = new(235, 235, 230), Good = new(150, 255, 170), Warm = new(255, 220, 110), Bad = new(255, 90, 70);

    public static Rgb OreColor(byte b) => b switch { Blocks.Silver => new Rgb(206, 216, 234), Blocks.Gold => new Rgb(255, 206, 60), _ => new Rgb(110, 245, 235) };

    public readonly GameKind Kind;
    public readonly int Humans;
    public readonly Random Random;
    public World World { get; private set; }
    public Player[] Players { get; private set; }
    public RoundPhase Phase { get; private set; } = RoundPhase.Intro;
    /// <summary>Seconds into this phase, and how long play lasts.</summary>
    public double Time, Length;
    public double Clock;
    /// <summary>Who won: 0, 1, or -1 for a draw (and for Night Raid, which is played together).</summary>
    public int Winner { get; private set; } = -1;
    public string[] Result { get; private set; } = Array.Empty<string>();
    public double Flash { get; private set; }
    public List<Shot> Shots = new();
    public List<Bit> Bits = new();
    public List<Gloamer> Gloamers = new();

    public Round(GameKind kind, int humans, Random random)
    {
        (Kind, Humans, Random) = (kind, humans, random);
        (World, Players) = Setup();
    }

    public bool Versus => Kind != GameKind.NightRaid;
    public Player? Rival(Player p) => Players.Length > 1 ? Players[1 - p.Id] : null;

    private (World, Player[]) Setup()
    {
        var world = World = new World(Kind, Random);
        var players = Players = Enumerable.Range(0, Kind == GameKind.NightRaid ? Humans : 2).Select(i => new Player(i) { Computer = i >= Humans }).ToArray();
        Shots.Clear();
        Bits.Clear();
        Gloamers.Clear();
        chain.Clear();
        Time = 0;
        foreach (var p in players)
        {
            var a = p.Id == 1 ? 1 : -1;
            if (Kind == GameKind.Paintball) Spawn(p, 24 + a * 9, 24, 1);
            else if (Kind == GameKind.HideAndSeek) Spawn(p, 24 + a * 3, 28, 1);
            else Spawn(p, 24 + a * 2, 21, 1);
        }
        switch (Kind)
        {
            case GameKind.GoldRush: SetupRush(); break;
            case GameKind.Paintball: Length = 90; foreach (var p in players) p.Items.Add(new Item(Tool.Wall, 10)); break;
            case GameKind.HideAndSeek: SetupHide(); break;
            case GameKind.NightRaid: SetupRaid(); break;
        }
        return (world, players);
    }

    /// <summary>Skips the intro card (or the swap card between halves).</summary>
    public void Skip()
    {
        if (Phase == RoundPhase.Intro && Time > .5 || Phase == RoundPhase.Half && Time > .8) Advance();
    }

    private void Advance()
    {
        if (Phase == RoundPhase.Half)
        {
            Hider = 1;
            Setup();
            Phase = RoundPhase.Intro;
            return;
        }
        Phase = RoundPhase.Play;
        Time = 0;
        if (Kind == GameKind.HideAndSeek) StartHiding();
        Sfx.Play(Sfx.Go, .7f);
    }

    private void End(int winner, params string[] lines)
    {
        Phase = RoundPhase.Done;
        Time = 0;
        Winner = winner;
        Result = lines;
    }

    // ---------- Placing people ----------

    public bool PutAt(Player p, int x, int z, int side)
    {
        if (x < 1 || z < 1 || x >= World.W - 1 || z >= World.D - 1 || World.TopAt(x, z) <= 0 || Far(x - World.WellX, z - 24) < 2.5) return false;
        var y = side > 0 ? World.TopAt(x, z) + 1 + Stand : World.BottomAt(x, z) - Stand;
        if (World.Blocked(x + .5, y, z + .5)) return false;
        (p.X, p.Y, p.Z, p.Side, p.Roll, p.Vy, p.TurnV, p.Pitch, p.KickX, p.KickZ, p.Grounded) = (x + .5, y, z + .5, side, side > 0 ? 0 : Math.PI, 0, 0, 0, 0, 0, true);
        return true;
    }

    /// <summary>Puts a player on the nearest clear ground, facing the middle.</summary>
    public void Spawn(Player p, int x, int z, int side)
    {
        for (var r = 0; r < 16; r++)
        for (var a = 0; a < 8 + r * 4; a++)
        {
            var t = a / (8.0 + r * 4) * Math.Tau;
            if (!PutAt(p, (int)Math.Round(x + Math.Cos(t) * r), (int)Math.Round(z + Math.Sin(t) * r), side)) continue;
            p.Yaw = Math.Atan2(24.5 - p.X, 24.5 - p.Z);
            return;
        }
    }

    private const double Stand = World.HalfTall + 1e-4;
    public static double Far(double x, double z) => Math.Sqrt(x * x + z * z);

    public static double Wrap(double a)
    {
        a = (a + Math.PI) % Math.Tau;
        return a < 0 ? a + Math.PI : a - Math.PI;
    }

    /// <summary>Whether p's eye has a clear line to q's middle.</summary>
    public bool Sees(Player p, Player q)
    {
        double dx = q.X - p.X, dy = q.Y - p.EyeY, dz = q.Z - p.Z, d = Math.Sqrt(dx * dx + dy * dy + dz * dz);
        return d < .3 || World.Cast(p.X, p.EyeY, p.Z, dx / d, dy / d, dz / d, d - .3, q.MaskCell) == null;
    }

    public void Burst(double x, double y, double z, Rgb c, int n)
    {
        for (var i = 0; i < n && Bits.Count < 90; i++)
            Bits.Add(new Bit { X = x, Y = y, Z = z, Vx = (Random.NextDouble() - .5) * 5, Vy = (Random.NextDouble() - .5) * 5, Vz = (Random.NextDouble() - .5) * 5, Life = .5 + Random.NextDouble() * .3, Color = c });
    }

    // ---------- Each tick ----------

    /// <param name="pads">What the human seats are holding; the computer fills in its own.</param>
    public void Step(params Pad[] pads)
    {
        Clock += Dt;
        Flash = Math.Max(0, Flash - Dt);
        foreach (var b in Bits)
        {
            b.Life -= Dt;
            b.Vy -= 12 * Dt * (b.Y > World.Core ? 1 : -1);
            b.X += b.Vx * Dt; b.Y += b.Vy * Dt; b.Z += b.Vz * Dt;
        }
        Bits.RemoveAll(b => b.Life <= 0);
        Time += Dt;
        foreach (var p in Players)
            if (!p.Computer) p.Pad = p.Id < pads.Length ? pads[p.Id] : default;
        if (Phase != RoundPhase.Play)
        {
            foreach (var p in Players) p.Last = p.Pad;
            if (Phase == RoundPhase.Intro && Time > IntroSeconds || Phase == RoundPhase.Half && Time > 4) Advance();
            return;
        }
        foreach (var p in Players)
        {
            if (p.Computer) Think(p);
            Move(p);
            if (Phase != RoundPhase.Play) return;
        }
        switch (Kind)
        {
            case GameKind.GoldRush: StepRush(); break;
            case GameKind.Paintball: StepShots(); break;
            case GameKind.HideAndSeek: StepHide(); return;
            case GameKind.NightRaid: StepRaid(); break;
        }
        if (Phase == RoundPhase.Play && Length - Time is <= 5 and > 0 && (int)(Time / 1) != (int)((Time - Dt) / 1)) Sfx.Play(Sfx.Beat, .6f);
        if (Phase == RoundPhase.Play && Time >= Length) TimeUp();
    }

    private void TimeUp()
    {
        switch (Kind)
        {
            case GameKind.GoldRush: EndOnPoints(Players[0].Banked.Sum(), Players[1].Banked.Sum()); break;
            case GameKind.Paintball: EndOnPoints(Players[0].Points, Players[1].Points); break;
            case GameKind.NightRaid: EndRaid(true); break;
        }
    }

    private void EndOnPoints(int a, int b) => End(a == b ? -1 : a > b ? 0 : 1, $"{a} - {b}");

    private const double BlueHold = .2;
    public const double Gravity = 24, WalkSpeed = 4.8, JumpSpeed = 8.6, KickUp = 29.5, KickDown = 25;

    private void Move(Player p)
    {
        var dead = p.Dead > 0;
        var s = p.Locked || dead ? default : p.Pad;
        var last = p.Last;
        p.Last = s;
        p.Cooldown -= Dt;
        p.Safe -= Dt;
        p.Splat -= Dt;
        p.Ping -= Dt;
        if ((p.MessageTime -= Dt) <= 0) p.Message = null;
        if (dead && (p.Dead -= Dt) <= 0) Respawn(p);

        // Blue tapped uses the item in hand, even on the move. Blue held a moment turns the stick into look
        // up and down, and swap item.
        if (s.Blue && !last.Blue) (p.BlueUsed, p.BlueHeld) = (false, 0);
        if (s.Blue) p.BlueHeld += Dt;
        var looking = s.Blue && p.BlueHeld > BlueHold;
        if (looking && (s.Up || s.Down))
        {
            p.BlueUsed = true;
            p.Pitch = Math.Clamp(p.Pitch + (s.Up ? 1 : -1) * 1.9 * Dt, -1.4, 1.4);
        }
        if (looking && p.Items.Count > 1 && (s.Left && !last.Left || s.Right && !last.Right))
        {
            p.BlueUsed = true;
            p.Selected = (p.Selected + 1) % p.Items.Count;
            if (!p.Computer) Sfx.Play(Sfx.Tick);
        }
        var use = !s.Blue && last.Blue && !p.BlueUsed;
        var jump = s.Red && !last.Red;
        var walk = looking ? 0 : (s.Up ? 1 : 0) - (s.Down ? 1 : 0);
        var turn = looking && p.Items.Count > 1 ? 0 : (s.Right ? 1 : 0) - (s.Left ? 1 : 0);
        p.TurnV += (turn * 2.6 - p.TurnV) * Math.Min(1, Dt * 9);
        p.Yaw += p.TurnV * Dt * p.Side;
        // Walking without digging eases the view back to level, so looking down never needs undoing.
        if (walk != 0 && !s.Green && !p.Computer) p.Pitch *= 1 - 1.6 * Dt;

        // A fresh push drops a disguise; a stick still held from walking there doesn't.
        var pushed = walk != 0 && !last.Up && !last.Down || s.Green && !last.Green;
        if (p.Masked && (pushed || jump || use))
        {
            Unmask(p);
            use = false;
        }
        if (!p.Masked) Walk(p, walk * (p.Computer ? RivalWalk : 1), jump);
        var flat = p.Side > 0 ? 0 : Math.PI;
        p.Roll += Math.Clamp(flat - p.Roll, -7 * Dt, 7 * Dt);

        var v = p.See();
        p.Target = World.Cast(v.X, v.Y, v.Z, v.Fx, v.Fy, v.Fz, 4.5, p.MaskCell);
        if (use) Use(p);
        Act(p, s.Green, v);
        if (Kind == GameKind.GoldRush && Phase == RoundPhase.Play) TryBank(p);
    }

    private void Walk(Player p, double walk, bool jump)
    {
        if (jump && p.Grounded)
        {
            p.Vy = JumpSpeed * p.Side;
            if (!p.Computer) Sfx.Play(Sfx.Jump, .5f);
        }
        double sx = Math.Sin(p.Yaw), sz = Math.Cos(p.Yaw);
        double dx = (sx * walk * WalkSpeed + p.KickX) * Dt, dz = (sz * walk * WalkSpeed + p.KickZ) * Dt;
        p.KickX *= 1 - 6 * Dt;
        p.KickZ *= 1 - 6 * Dt;
        var bumped = false;
        if (!World.Blocked(p.X + dx, p.Y, p.Z)) p.X += dx; else bumped = true;
        if (!World.Blocked(p.X, p.Y, p.Z + dz)) p.Z += dz; else bumped = true;
        // One-block steps are climbed without pressing jump.
        if (bumped && p.Grounded && walk != 0 && !World.Blocked(p.X + sx * Math.Sign(walk) * .3, p.Y + 1.05 * p.Side, p.Z + sz * Math.Sign(walk) * .3)) p.Vy = JumpSpeed * p.Side;
        double r = Far(p.X - 24, p.Z - 24), edge = World.Radius + 4;
        if (r > edge) (p.X, p.Z) = (24 + (p.X - 24) * edge / r, 24 + (p.Z - 24) * edge / r);

        p.Vy = Math.Clamp(p.Vy - Gravity * p.Side * Dt, -32, 32);
        var y = p.Y + p.Vy * Dt;
        if (!World.Blocked(p.X, y, p.Z))
        {
            p.Y = y;
            p.Grounded = false;
        }
        else
        {
            if (p.Vy * p.Side < 0)
            {
                var floor = p.Side > 0 ? Math.Floor(y - World.HalfTall) + 1 + Stand : Math.Floor(y + World.HalfTall) - Stand;
                if (!World.Blocked(p.X, floor, p.Z)) p.Y = floor;
                p.Grounded = true;
            }
            p.Vy = 0;
        }
        var side = p.Y > World.Core + .4 ? 1 : p.Y < World.Core - .4 ? -1 : p.Side;
        if (side == p.Side) return;
        p.Side = side;
        p.Grounded = false;
        if (Math.Abs(p.Vy) < 6) return;
        // The core flings you out the far side.
        p.Vy = side * (side > 0 ? KickUp : KickDown);
        p.Pitch = 0;
        if (!p.Computer) Sfx.Play(Sfx.Teleport, .8f, side > 0 ? 1.1f : .75f);
    }

    /// <summary>
    /// How far off a point is if it can be hit: within reach and roughly ahead, else 0. Only the turn
    /// matters, not looking up or down, so someone a step higher or lower is still fair game.
    /// </summary>
    private static double InReach(in View v, double x, double y, double z, double reach)
    {
        double dx = x - v.X, dz = z - v.Z, flat = Far(dx, dz);
        if (flat > reach || Math.Abs(y - v.Y) > 4) return 0;
        return flat < .6 || dx * v.Fx + dz * v.Fz > .8 * flat * Far(v.Fx, v.Fz) ? Math.Max(.01, flat) : 0;
    }

    /// <summary>Green: shoot, hit, tag or dig, depending on the game and what's in front.</summary>
    private void Act(Player p, bool green, in View v)
    {
        if (green && !p.Masked)
        {
            if (Kind == GameKind.Paintball)
            {
                if (p.Cooldown <= 0) Shoot(p, v);
                return;
            }
            if (Kind == GameKind.NightRaid && Swat(p, v) || Kind == GameKind.GoldRush && Rob(p, v) || Kind == GameKind.HideAndSeek && Tag(p, v))
            {
                p.DigCell = -1;
                return;
            }
            if (p.Target is { } t)
            {
                var i = World.At(t.X, t.Y, t.Z);
                if (p.DigCell != i) (p.DigCell, p.DigTime) = (i, 0);
                p.DigTime += Dt * (p.Computer ? RivalDig : 1);
                if (p.DigTime >= Blocks.Hard[World.Cells[i]])
                {
                    p.DigCell = -1;
                    Break(p, i);
                }
                return;
            }
        }
        p.DigCell = -1;
    }

    private void Break(Player p, int i)
    {
        var b = World.Cells[i];
        if (Rival(p) is { Masked: true } q && q.MaskCell == i)
        {
            Found();
            return;
        }
        if (Kind == GameKind.GoldRush && Blocks.IsOre(b))
        {
            PopVein(p, i, b);
            return;
        }
        var (x, y, z) = World.Where(i);
        if (b == Blocks.Lantern && p.Items.Find(a => a.Tool == Tool.Lamp) is { } lamps) lamps.Count++;
        else if (p.Items.Find(a => a.Tool == Tool.Wall) is { } walls) walls.Count = Math.Min(99, walls.Count + 1);
        World.Set(i, 0);
        Burst(x + .5, y + .5, z + .5, Blocks.Average(b), 5);
        if (!p.Computer) Sfx.PlayVaried(Sfx.Break, .5f);
    }

    /// <summary>Blue: put down a wall or lantern, or copy the block you're looking at.</summary>
    private void Use(Player p)
    {
        if (p.Item is not { } item) return;
        if (item.Tool == Tool.Mask)
        {
            var id = p.Target is { } a ? World.Cells[World.At(a.X, a.Y, a.Z)] : p.Side > 0 ? Blocks.Grass : Blocks.Moss;
            if (Mask(p, id)) p.Say("HOLD STILL", Good);
            else if (!p.Computer) Sfx.Play(Sfx.Error, .5f);
            return;
        }
        if (item.Count < 1 || p.Target is not { } t || !World.Inside(t.X + t.Nx, t.Y + t.Ny, t.Z + t.Nz)) return;
        var i = World.At(t.X + t.Nx, t.Y + t.Ny, t.Z + t.Nz);
        if (World.Cells[i] != 0) return;
        World.Cells[i] = Blocks.Brick;
        var squashed = Players.Any(q => !q.Masked && World.Blocked(q.X, q.Y, q.Z));
        World.Cells[i] = 0;
        if (squashed) return;
        World.Set(i, item.Tool == Tool.Lamp ? Blocks.Lantern : Blocks.Brick);
        item.Count--;
        Sfx.Play(Sfx.Place, .6f);
    }
}
