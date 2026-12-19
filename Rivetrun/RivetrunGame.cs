using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Inputs;
using Core.Scores;
using Core.Sounds;
using Rivetrun.Bits;

namespace Rivetrun;

public enum Phase { Ready, Play, Dead, Over, Clear }

/// <summary>
/// Rivetrun: Nib, an otter mechanic with a rivet gun, sprints a delivery through a scrapyard at dusk.
/// The act scrolls ahead of where Nib faces. Run flat out for about 2.5 s and the Overdrive meter fills:
/// top speed rises, rivets pierce, and Nib smashes rust walls and runs over snails and bees. Stopping,
/// slamming into a wall or taking a hit drains it. Every act has a low road of rust walls for players who
/// keep their speed and a high road over springs for everyone else.
/// Stick runs (hold up to fire at 45°). Green jumps (hold for height), Blue fires, Red dashes (breaks
/// crates, kills what it hits, can't be hurt while dashing). Yellow pauses, as everywhere.
///
/// Runs in fixed 60-per-second ticks timed by a clock, so its speed doesn't depend on the frame rate.
/// </summary>
public partial class RivetrunGame : IPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int TicksPerSecond = 60;
    private const double TickMs = 1000.0 / TicksPerSecond;
    private const int T = Yard.T, R = Yard.Rows;
    public const int StartLives = 3, EndTicks = 360;

    // Movement, in pixels per tick (and per tick squared). Tuned in the browser prototype.
    public const float Acc = .09f, AirAcc = .06f, Turn = .22f, MaxSpeed = 1.3f, OverSpeed = 1.85f, Gravity = .19f;
    public const float JumpSpeed = -3.05f, JumpCut = .42f, SpringSpeed = -4.0f, DashSpeed = 2.7f, MaxFall = 3.9f;
    public const int DashTicks = 12, DashCooldown = 42, BeltCarryHundredths = 55;
    /// <summary>About 2.5 s at top speed fills Overdrive; it drains in under a second when you slow right down.</summary>
    public const float OdFill = 1f / 150, OdDrain = 1f / 45, OdKeep = .55f;

    private readonly Func<double> clockMs;
    private readonly Random rng = new(7);
    private readonly Dictionary<string, int> events = new();
    private double lastMs = double.NaN, accumulatedMs;
    private readonly MusicLoop music = new();
    private int tick, clockTicks, phaseT, boltSoundAt = -99;

    public RivetrunGame(Func<double>? clockMs = null, Yard? yard = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.clockMs = clockMs;
        Yard = yard ?? Yard.ScrapyardSprint();
        foreach (var s in Yard.Foes)
        {
            var f = new Foe { Kind = s.Kind, X = s.X * T, Y = s.Y * T, W = 4, H = 4, Vx = -.3f, Hp = 2, Base = s.Y * T };
            if (s.Kind == FoeKind.Bee) { f.W = 3; f.H = 3; f.Hp = 1; }
            if (s.Kind == FoeKind.Turret) { f.Hp = 3; f.Vx = 0; }
            Foes.Add(f);
        }
        Checkpoint = Yard.Checkpoints[0];
        Spawn();
        CamX = CamTarget();
        Phase = Phase.Ready;
        phaseT = 80;
        Banner(Yard.Name, 80, Brass);
    }

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => "rivetrun-1p";
    public string HighScoreTitle => "RIVETRUN";
    public int FinalScore => Score;

    // Read-only views, for tests and tools.
    public Yard Yard { get; }
    public Nib Nib { get; private set; } = null!;
    public List<Foe> Foes { get; } = new();
    public List<Shot> Shots { get; } = new();
    public List<Pellet> Pellets { get; } = new();
    public Phase Phase { get; private set; }
    public int Ticks => tick;
    /// <summary>Ticks spent playing the act, which sets the time bonus.</summary>
    public int ClockTicks => clockTicks;
    public int Score { get; private set; }
    public int Bolts { get; private set; }
    public int Lives { get; private set; } = StartLives;
    public int Checkpoint { get; private set; }
    public int TimeBonus { get; private set; }
    public float CamX { get; private set; }
    /// <summary>The columns where Nib lost a life.</summary>
    public List<int> Deaths { get; } = new();
    /// <summary>How often something happened: HIT, DEATH, FALL, BOLT, CRATE, SMASH, OVERDRIVE, SPRING, KILL, STOMP, DASH,
    /// CHECKPOINT, SPREAD, BOUNCE, UP, CLEAR.</summary>
    public int Count(string what) => events.GetValueOrDefault(what);
    private void Note(string what)
    {
        events[what] = Count(what) + 1;
        switch (what)
        {
            case "DASH": Sfx.PlayVaried(Sfx.Dash); break;
            case "BOLT":
                if (tick - boltSoundAt < 4) break;
                boltSoundAt = tick;
                Sfx.Play(Sfx.Pickup, 0.5f, 1 + 0.04f * (Bolts % 8));
                break;
            case "CRATE": Sfx.PlayVaried(Sfx.Break); break;
            case "SMASH": Sfx.Play(RivetrunSounds.Smash); break;
            case "OVERDRIVE": Sfx.Play(RivetrunSounds.Overdrive); break;
            case "SPRING": Sfx.PlayVaried(Sfx.BigJump, 0.8f); break;
            case "KILL": Sfx.PlayVaried(Sfx.Pop); break;
            case "STOMP": Sfx.Play(Sfx.Hit); break;
            case "HIT": Sfx.Play(Sfx.Hurt); break;
            case "DEATH": Sfx.Play(Sfx.Die); break;
            case "CHECKPOINT": Sfx.Play(Sfx.Match); break;
            case "SPREAD" or "BOUNCE": Sfx.Play(Sfx.PowerUp); break;
            case "UP": Sfx.Play(Sfx.ExtraLife); break;
            case "CLEAR": Sfx.Play(Sfx.LevelUp); break;
        }
    }

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console)
    {
        var n = Nib;
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        var green = buttons.IsGreenPushed();
        var red = buttons.IsRedPushed();
        n.Left = stick.IsLeft();
        n.Right = stick.IsRight();
        n.Up = stick.IsUp();
        n.Fire = buttons.IsBluePushed();
        n.JumpHeld = green;
        if (green && !n.GreenWas) n.JumpPressed = true;
        if (red && !n.RedWas) n.DashPressed = true;
        n.GreenWas = green;
        n.RedWas = red;

        // Green: can jump. Red: dash is ready. Blue: the gun, always ready while playing. Written only when
        // they change (each write is a slow I2C transfer), or every half second.
        var on = Phase == Phase.Play;
        var lights = (Red: on && n.DashCd == 0, Green: on && (n.Ground || n.Coyote > 0) || Phase is Phase.Over or Phase.Clear && phaseT > 90, Blue: on);
        if (lights == n.LightsShown && tick - n.LightsWrittenAt < TicksPerSecond / 2) return;
        console.LightButtons(red: lights.Red, green: lights.Green, blue: lights.Blue, yellow: false);
        n.LightsShown = lights;
        n.LightsWrittenAt = tick;
    }

    // ---------- Ticks ----------

    public void Update()
    {
        var now = clockMs();
        if (double.IsNaN(lastMs)) lastMs = now - TickMs;
        accumulatedMs += Math.Min(200, now - lastMs);
        lastMs = now;
        var ticks = (int)(accumulatedMs / TickMs);
        accumulatedMs -= ticks * TickMs;
        for (var i = 0; i < Math.Min(ticks, 10); i++) Tick();
        PlayMusic();
    }

    /// <summary>Up a gear in Overdrive, softer while Nib is down, and silent at the end of the act.</summary>
    private void PlayMusic()
    {
        if (Phase is Phase.Over or Phase.Clear || Phase == Phase.Dead && Lives <= 0) return;
        music.Play(RivetrunMusic.Sprint, Nib.Over ? 1 : 0, Phase == Phase.Dead ? 0.35f : 0.6f);
    }

    private void Tick()
    {
        tick++;
        UpdateEffects();
        var n = Nib;
        switch (Phase)
        {
            case Phase.Ready:
                if (--phaseT <= 0) Phase = Phase.Play;
                break;
            case Phase.Dead:
                if (--phaseT > 0) break;
                if (Lives <= 0) { Phase = Phase.Over; phaseT = 0; }
                else
                {
                    Spawn();
                    Shots.Clear();
                    Pellets.Clear();
                    Phase = Phase.Ready;
                    phaseT = 50;
                }
                break;
            case Phase.Over:
            case Phase.Clear:
                phaseT++;
                if (State == GameOverState.None && (phaseT > EndTicks || phaseT > 90 && n.JumpPressed)) State = GameOverState.EndOfGame;
                break;
            default:
                clockTicks++;
                MoveNib();
                if (Phase != Phase.Play) break;
                MoveShots();
                MoveFoes();
                CamX += (CamTarget() - CamX) * .14f;
                break;
        }
        n.JumpPressed = n.DashPressed = false;
    }

    private void Spawn()
    {
        var cx = Checkpoint;
        Nib = new Nib { X = cx * T, Inv = 60 };
        for (var r = 0; r < R; r++)
            if (Yard.Solid(cx, r)) { Nib.Y = r * T - Nib.H; break; }
    }

    private float CamTarget()
    {
        var n = Nib;
        var lead = n.Face > 0 ? 20 : 40;
        return Math.Clamp(n.X + 2 - lead + n.Vx * 10, 0, Yard.Width * T - 64);
    }

    private static int Fl(float v) => (int)MathF.Floor(v);

    // ---------- Moving through the tiles ----------

    /// <summary>Moves along x in steps of at most 2 px. <paramref name="tryBreak"/> may clear a block in the way.</summary>
    private bool MoveX(Body e, float dx, Func<int, int, bool>? tryBreak = null)
    {
        var rem = dx;
        while (MathF.Abs(rem) > 1e-6f)
        {
            var d = MathF.Abs(rem) > 2 ? MathF.Sign(rem) * 2 : rem;
            rem -= d;
            e.X += d;
            int y0 = Fl(e.Y / T), y1 = Fl((e.Y + e.H - .01f) / T);
            var tx = d > 0 ? Fl((e.X + e.W - .01f) / T) : Fl(e.X / T);
            var blocked = false;
            for (var ty = y0; ty <= y1; ty++)
            {
                if (!Yard.Solid(tx, ty)) continue;
                if (tryBreak != null && tryBreak(tx, ty) && !Yard.Solid(tx, ty)) continue;
                blocked = true;
            }
            if (!blocked) continue;
            e.X = d > 0 ? tx * T - e.W : (tx + 1) * T;
            e.Vx = 0;
            return true;
        }
        return false;
    }

    /// <summary>Moves along y. Landing sets Ground; a bump from below returns the block that was hit.</summary>
    private (int Tx, int Ty)? MoveY(Body e, float dy)
    {
        var rem = dy;
        e.Ground = false;
        while (MathF.Abs(rem) > 1e-6f)
        {
            var d = MathF.Abs(rem) > 2 ? MathF.Sign(rem) * 2 : rem;
            rem -= d;
            var oldBottom = e.Y + e.H;
            e.Y += d;
            int x0 = Fl(e.X / T), x1 = Fl((e.X + e.W - .01f) / T);
            if (d > 0)
            {
                var ty = Fl((e.Y + e.H - .01f) / T);
                for (var tx = x0; tx <= x1; tx++)
                {
                    var t = Yard[tx, ty];
                    if (!Tile.IsSolid(t) && !(t == Tile.Plank && oldBottom <= ty * T + .01f)) continue;
                    e.Y = ty * T - e.H;
                    e.Vy = 0;
                    e.Ground = true;
                    e.GroundTile = t;
                    return null;
                }
            }
            else
            {
                var ty = Fl(e.Y / T);
                for (var tx = x0; tx <= x1; tx++)
                {
                    if (!Yard.Solid(tx, ty)) continue;
                    e.Y = (ty + 1) * T;
                    e.Vy = 0;
                    return (tx, ty);
                }
            }
        }
        return null;
    }

    // ---------- Nib ----------

    private void MoveNib()
    {
        var n = Nib;
        var dir = (n.Right ? 1 : 0) - (n.Left ? 1 : 0);
        if (n.Inv > 0) n.Inv--;
        if (n.DashCd > 0) n.DashCd--;
        if (n.FireCd > 0) n.FireCd--;
        if (n.SpringT > 0) n.SpringT--;
        if (n.JumpPressed) n.Buffer = 7;
        else if (n.Buffer > 0) n.Buffer--;
        if (n.DashPressed && n.DashCd == 0)
        {
            n.DashT = DashTicks;
            n.DashCd = DashCooldown;
            if (dir != 0) n.Face = dir;
            Note("DASH");
            Burst(n.X + 2, n.Y + 3, 6, Color.White, .8f, 12, 0);
        }
        var top = n.Over ? OverSpeed : MaxSpeed;
        if (n.DashT > 0)
        {
            n.DashT--;
            n.Vx = n.Face * DashSpeed * (n.Over ? 1.15f : 1);
            n.Vy = 0;
        }
        else
        {
            var a = n.Ground ? Acc : AirAcc;
            var sp = MathF.Abs(n.Vx);
            if (dir != 0)
            {
                n.Face = dir;
                if (dir * n.Vx < 0) n.Vx += dir * Turn;
                else if (sp < top) n.Vx = dir * MathF.Min(top, sp + a);
                else n.Vx = dir * MathF.Max(top, sp - .05f);
            }
            else
            {
                n.Vx *= n.Ground ? .78f : .97f;
                if (MathF.Abs(n.Vx) < .05f) n.Vx = 0;
            }
            n.Vy += Gravity;
            if (n.Vy < 0 && !n.JumpHeld && n.SpringT == 0) n.Vy += JumpCut;
            if (n.Vy > MaxFall) n.Vy = MaxFall;
            if (n.Ground) n.Coyote = 6;
            else if (n.Coyote > 0) n.Coyote--;
            // A jump never slows a rise that's already faster, such as a spring's.
            if (n.Buffer > 0 && n.Coyote > 0 && n.Vy > JumpSpeed)
            {
                n.Vy = JumpSpeed;
                n.Buffer = 0;
                n.Coyote = 0;
                Sfx.Play(Sfx.Jump, 0.8f);
            }
        }

        // Overdrive.
        var speed = MathF.Abs(n.Vx);
        if (speed >= MaxSpeed - .12f) n.Od = MathF.Min(1, n.Od + OdFill);
        else if (speed < .7f) n.Od = MathF.Max(0, n.Od - OdDrain);
        if (n.Od >= 1 && !n.Over)
        {
            n.Over = true;
            Note("OVERDRIVE");
            shake = 4;
            Banner("OVERDRIVE", 60, Gold);
            Burst(n.X + 2, n.Y + 3, 16, Gold, 1.5f);
        }
        if (n.Over && n.Od < OdKeep) n.Over = false;

        var carry = n.Ground ? n.GroundTile == Tile.BeltLeft ? -BeltCarryHundredths / 100f : n.GroundTile == Tile.BeltRight ? BeltCarryHundredths / 100f : 0 : 0;
        bool Breaker(int tx, int ty)
        {
            var t = Yard[tx, ty];
            if (t == Tile.Rust && n.Over) { Break(tx, ty); return true; }
            if (Tile.IsCrate(t) && (n.DashT > 0 || n.Over)) { Break(tx, ty); return true; }
            return false;
        }
        var before = n.Vx;
        if (MoveX(n, n.Vx + carry, Breaker) && n.DashT > 0) n.DashT = 0;
        if (n.Over && MathF.Abs(n.Vx) < MathF.Abs(before) * .5f) n.Od = MathF.Max(0, n.Od - .2f);
        var wasGround = n.Ground;
        var fallSpeed = n.Vy;
        var bonk = MoveY(n, n.Vy);
        if (n.Ground && !wasGround && fallSpeed > 1.8f) Sfx.Play(Sfx.Land, 0.6f);
        if (bonk is { } b && Tile.IsCrate(Yard[b.Tx, b.Ty])) Break(b.Tx, b.Ty);
        n.Anim += MathF.Abs(n.Vx) * .25f;
        if (tick % 2 == 0)
        {
            n.Trail.Insert(0, (n.X, n.Y, n.Face));
            if (n.Trail.Count > 5) n.Trail.RemoveAt(5);
        }
        if (n.Fire && n.FireCd == 0) Fire();

        // What Nib touches: bolts, springs, spikes.
        int x0 = Fl(n.X / T), x1 = Fl((n.X + n.W - .01f) / T), y0 = Fl(n.Y / T), y1 = Fl((n.Y + n.H - .01f) / T);
        for (var ty = y0; ty <= y1; ty++)
        for (var tx = x0; tx <= x1; tx++)
        {
            var t = Yard[tx, ty];
            if (t == Tile.Bolt)
            {
                Yard[tx, ty] = Tile.Empty;
                Bolts++;
                Score += 10;
                Note("BOLT");
                Burst(tx * T + 2, ty * T + 2, 3, BoltGold, .6f, 14, 0);
                if (Bolts % 100 == 0) { Lives++; Note("UP"); Banner("1UP", 70, Mint); }
            }
            else if (t == Tile.Spring && n.Vy >= 0 && n.SpringT < 20)
            {
                n.Vy = SpringSpeed;
                n.SpringT = 30;
                n.Ground = false;
                n.Coyote = 0;
                n.Y = MathF.Min(n.Y, ty * T - n.H + 2);
                Note("SPRING");
                Burst(tx * T + 2, ty * T, 6, Gold, 1, 16);
            }
            else if (t == Tile.Spikes && n.Y + n.H > ty * T + 1) Hurt();
        }
        if (Phase != Phase.Play) return;
        if (n.Y > Yard.Height + 6)
        {
            Note("FALL");
            Die();
            return;
        }
        for (var i = Yard.Checkpoints.Length - 1; i >= 0; i--)
        {
            var c = Yard.Checkpoints[i];
            if (c <= Checkpoint || n.X < c * T) continue;
            Checkpoint = c;
            Note("CHECKPOINT");
            Banner("CHECKPOINT", 60, Mint);
            Burst(c * T + 2, (R - 3) * T, 12, Mint, 1);
            break;
        }
        if (n.X >= Yard.ExitX * T)
        {
            Phase = Phase.Clear;
            phaseT = 0;
            Note("CLEAR");
            TimeBonus = Math.Max(0, (int)MathF.Round((150 - clockTicks / 60f) * 20));
            Score += TimeBonus + Bolts * 5;
            Burst(n.X, n.Y, 30, Mint, 2, 50);
        }
    }

    private void Hurt()
    {
        var n = Nib;
        if (n.Inv > 0 || n.DashT > 0 || Phase != Phase.Play) return;
        n.Hearts--;
        n.Inv = 90;
        n.Od = 0;
        n.Over = false;
        n.Vx = -n.Face * 1.4f;
        n.Vy = -2;
        shake = 6;
        Note("HIT");
        Burst(n.X + 2, n.Y + 3, 8, Color.FromArgb(255, 80, 60), 1.2f);
        if (n.Hearts <= 0) Die();
    }

    private void Die()
    {
        var n = Nib;
        Phase = Phase.Dead;
        phaseT = 80;
        Lives--;
        shake = 8;
        Note("DEATH");
        Deaths.Add((int)(n.X / T));
        Burst(n.X + 2, n.Y + 3, 24, Fur, 1.6f, 40);
        Burst(n.X + 2, n.Y + 3, 10, Goggle, 1.2f, 30);
    }

    /// <summary>Breaks a crate (and hands out what's in it) or a whole rust wall.</summary>
    private void Break(int tx, int ty)
    {
        var t = Yard[tx, ty];
        var n = Nib;
        if (t == Tile.Rust)
        {
            var stack = new Stack<(int X, int Y)>();
            stack.Push((tx, ty));
            var count = 0;
            while (stack.Count > 0)
            {
                var (x, y) = stack.Pop();
                if (Yard[x, y] != Tile.Rust) continue;
                Yard[x, y] = Tile.Empty;
                count++;
                Burst(x * T + 2, y * T + 2, 4, RustLight, 1.6f, 30, .12f);
                stack.Push((x + 1, y));
                stack.Push((x - 1, y));
                stack.Push((x, y + 1));
                stack.Push((x, y - 1));
            }
            shake = 10;
            Score += 20 * count;
            Note("SMASH");
            return;
        }
        if (!Tile.IsCrate(t)) return;
        Yard[tx, ty] = Tile.Empty;
        Burst(tx * T + 2, ty * T + 2, 10, CrateRim(t), 1.2f, 26);
        Score += 50;
        Note("CRATE");
        switch (t)
        {
            case Tile.BoltCrate:
                Bolts += 5;
                Score += 50;
                Banner("+5", 40, BoltGold);
                break;
            case Tile.SpreadCrate:
                n.Weapon = Weapon.Spread;
                n.Ammo = 40;
                Note("SPREAD");
                Banner("SPREAD", 70, SpreadTeal);
                break;
            case Tile.BounceCrate:
                n.Weapon = Weapon.Bounce;
                n.Ammo = 40;
                Note("BOUNCE");
                Banner("BOUNCE", 70, BounceMagenta);
                break;
        }
    }

    // ---------- Shots ----------

    private void Fire()
    {
        var n = Nib;
        float ox = n.Face > 0 ? n.X + n.W : n.X - 1, oy = n.Y + 3, baseAngle = n.Up ? -MathF.PI / 4 : 0;
        void Make(float angle, Weapon k, float speed) => Shots.Add(new Shot
        {
            X = ox, Y = oy, Vx = MathF.Cos(angle) * speed * n.Face + n.Vx * .5f, Vy = MathF.Sin(angle) * speed, Kind = k,
            Life = k == Weapon.Bounce ? 70 : 26, Pierce = n.Over && k == Weapon.Rivet,
        });
        switch (n.Weapon)
        {
            case Weapon.Spread:
                foreach (var a in new[] { -.32f, 0, .32f }) Make(baseAngle + a, Weapon.Spread, 3);
                n.FireCd = 14;
                break;
            case Weapon.Bounce:
                Make(n.Up ? -.9f : -.35f, Weapon.Bounce, 2.6f);
                n.FireCd = 12;
                break;
            default:
                Make(baseAngle, Weapon.Rivet, 3.3f);
                n.FireCd = 9;
                break;
        }
        Sfx.PlayVaried(RivetrunSounds.Rivet, n.Weapon == Weapon.Rivet ? 1 : 0.9f);
        if (n.Weapon != Weapon.Rivet && --n.Ammo <= 0) n.Weapon = Weapon.Rivet;
        Burst(ox, oy, 2, Color.FromArgb(255, 220, 140), .5f, 6, 0);
    }

    private void MoveShots()
    {
        foreach (var s in Shots)
        {
            s.Life--;
            var steps = (int)MathF.Ceiling(MathF.Max(MathF.Abs(s.Vx), MathF.Abs(s.Vy)) / 1.5f);
            for (var i = 0; i < steps && s.Life > 0; i++)
            {
                if (s.Kind == Weapon.Bounce) s.Vy += .15f / steps;
                s.X += s.Vx / steps;
                s.Y += s.Vy / steps;
                int tx = Fl(s.X / T), ty = Fl(s.Y / T);
                var t = Yard[tx, ty];
                if (Tile.IsSolid(t))
                {
                    if (Tile.IsCrate(t)) { Break(tx, ty); s.Life = 0; break; }
                    if (s.Kind == Weapon.Bounce && s.Bounces < 3 && s.Vy > 0 && !Yard.Solid(Fl((s.X - s.Vx / steps) / T), ty))
                    {
                        s.Y -= s.Vy / steps;
                        s.Vy = -MathF.Abs(s.Vy) * .8f - .6f;
                        s.Bounces++;
                        continue;
                    }
                    s.Life = 0;
                    Burst(s.X - s.Vx / steps, s.Y - s.Vy / steps, 2, Color.FromArgb(200, 200, 220), .5f, 8, 0);
                    break;
                }
                foreach (var f in Foes)
                {
                    if (!f.Alive || !f.Active || s.Hit?.Contains(f) == true) continue;
                    if (s.X < f.X - .5f || s.X > f.X + f.W + .5f || s.Y < f.Y - .5f || s.Y > f.Y + f.H + .5f) continue;
                    HitFoe(f, s.Kind == Weapon.Bounce ? 2 : 1);
                    if (s.Pierce) (s.Hit ??= new List<Foe>()).Add(f);
                    else { s.Life = 0; break; }
                }
            }
            if (s.Y > Yard.Height + 4 || s.Y < -20) s.Life = 0;
        }
        Shots.RemoveAll(s => s.Life <= 0);
        var n = Nib;
        foreach (var p in Pellets)
        {
            p.X += p.Vx;
            p.Y += p.Vy;
            p.Life--;
            if (Yard.Solid(Fl(p.X / T), Fl(p.Y / T))) p.Life = 0;
            else if (p.X >= n.X && p.X <= n.X + n.W && p.Y >= n.Y && p.Y <= n.Y + n.H)
            {
                p.Life = 0;
                Hurt();
            }
        }
        Pellets.RemoveAll(p => p.Life <= 0);
    }

    // ---------- Foes ----------

    private void KillFoe(Foe f)
    {
        f.Alive = false;
        Score += f.Kind switch { FoeKind.Turret => 300, FoeKind.Bee => 150, _ => 100 };
        Note("KILL");
        Burst(f.X + f.W / 2f, f.Y + f.H / 2f, 14, f.Kind switch { FoeKind.Bee => BeeYellow, FoeKind.Turret => TurretEye, _ => ShellBrass }, 1.4f, 30);
    }

    private void HitFoe(Foe f, int damage)
    {
        f.Hp -= damage;
        f.Hurt = 6;
        if (f.Hp <= 0) KillFoe(f);
    }

    private void MoveFoes()
    {
        var n = Nib;
        foreach (var f in Foes)
        {
            if (!f.Alive) continue;
            if (!f.Active && f.X < CamX + 80 && f.X > CamX - 20) f.Active = true;
            if (!f.Active) continue;
            f.T++;
            if (f.Hurt > 0) f.Hurt--;
            switch (f.Kind)
            {
                case FoeKind.Snail:
                {
                    f.Vy = MathF.Min(MaxFall, f.Vy + Gravity);
                    if (MoveX(f, f.Vx)) f.Vx = f.Vx != 0 ? -f.Vx : .3f;
                    MoveY(f, f.Vy);
                    if (f.Ground)
                    {
                        // Turn back at a ledge rather than walk off it.
                        var ahead = f.Vx > 0 ? Fl((f.X + f.W + .5f) / T) : Fl((f.X - .5f) / T);
                        var t = Yard[ahead, Fl((f.Y + f.H + 1) / T)];
                        if (!Tile.IsSolid(t) && t != Tile.Plank) f.Vx = -f.Vx;
                    }
                    if (f.Y > Yard.Height) f.Alive = false;
                    break;
                }
                case FoeKind.Bee:
                {
                    var dx = n.X - f.X;
                    if (MathF.Abs(dx) < 44)
                    {
                        f.X += MathF.Sign(dx) * .32f;
                        f.Base += MathF.Sign(n.Y - f.Base) * .12f;
                    }
                    f.Y = f.Base + MathF.Sin(f.T * .08f) * 4;
                    break;
                }
                default:
                    f.Face = n.X < f.X ? -1 : 1;
                    if (--f.Cd <= 0 && MathF.Abs(n.X - f.X) < 52)
                    {
                        float dx = n.X - f.X, dy = n.Y + 3 - (f.Y + 1), d = MathF.Max(1, MathF.Sqrt(dx * dx + dy * dy));
                        Pellets.Add(new Pellet { X = f.X + 2, Y = f.Y + 1, Vx = dx / d * 1.1f, Vy = dy / d * 1.1f, Life = 140 });
                        f.Cd = 110;
                        Sfx.Play(Sfx.EnemyShot, 0.7f);
                        Burst(f.X + 2, f.Y, 3, Color.FromArgb(255, 90, 60), .5f, 10, 0);
                    }
                    break;
            }
            if (Phase != Phase.Play || !Overlaps(n, f)) continue;
            if (f.Kind != FoeKind.Turret && (n.DashT > 0 || n.Over))
            {
                KillFoe(f);
                shake = 3;
            }
            else if (n.Vy > .4f && n.Y + n.H - f.Y < 3.5f)
            {
                HitFoe(f, f.Kind == FoeKind.Turret ? 1 : 9);
                Note("STOMP");
                n.Vy = -2.6f;
                n.SpringT = 8;
            }
            else Hurt();
        }
    }

    private static bool Overlaps(Body a, Body b) => a.X < b.X + b.W && a.X + a.W > b.X && a.Y < b.Y + b.H && a.Y + a.H > b.Y;
}
