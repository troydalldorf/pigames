using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using Core.Scores;
using Core.Sounds;
using SpikeRush.Bits;

namespace SpikeRush;

public enum SpikeRushMode
{
    /// <summary>One runner, the whole screen, as far as you can go.</summary>
    Solo,
    /// <summary>Two lanes on the same course, one facing each seat. Best of three.</summary>
    Duel,
}

/// <summary>
/// Spike Rush: an auto-runner. Green jumps (hold for higher), Blue flips gravity to run on the
/// ceiling (once more in mid-air), Red dashes through anything; three shards earn a dash. The
/// course speeds up through five zones, then loops faster. In a duel, every third shard drops a
/// spike tower in front of the rival, and the first to crash loses the round.
///
/// Runs in fixed 60-per-second ticks timed by a clock, so its speed doesn't depend on the frame rate.
/// </summary>
public class SpikeRushGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int TicksPerSecond = 60;
    private const double TickMs = 1000.0 / TicksPerSecond;
    private const int IntroTicks = 70, SoloEndTicks = 150, RoundPauseTicks = 150, MatchEndTicks = 210;

    private static readonly Color RunnerColor = Color.FromArgb(125, 249, 255);
    private static readonly Color RunnerTop = Color.FromArgb(230, 253, 255);
    private static readonly Color Eye = Color.FromArgb(13, 10, 31);
    private static readonly Color Shard = Color.FromArgb(255, 210, 63);
    private static readonly Color Pink = Color.FromArgb(255, 59, 107);
    private static readonly Color DashRed = Color.FromArgb(255, 59, 48);
    private static readonly Color DashEmpty = Color.FromArgb(58, 20, 32);
    private static readonly Color PipEmpty = Color.FromArgb(43, 37, 64);

    private readonly SpikeRushMode mode;
    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly Runner[] runners;
    private readonly int[] wins = new int[2];
    private double lastMs = double.NaN, accumulatedMs;
    private readonly MusicLoop music = new();
    private int tick, introLeft = IntroTicks;
    private int roundOverAt = -1, roundWinner = -1;

    public SpikeRushGame(SpikeRushMode mode = SpikeRushMode.Solo, Func<double>? clockMs = null, Random? random = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        runners = mode == SpikeRushMode.Duel ? new Runner[2] : new Runner[1];
        NewRound();
    }

    private bool Duel => mode == SpikeRushMode.Duel;

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => "spikerush-1p";
    public string HighScoreTitle => "SPIKE RUSH";
    /// <summary>The duel has no table: a score of 0 never qualifies.</summary>
    public int FinalScore => Duel ? 0 : runners[0].Score;

    // Read-only views, for tests and tools.
    public int Ticks => tick;
    public int Wins(int player) => wins[player];
    public Lane LaneOf(int player) => runners[player].Lane;
    public bool Alive(int player) => runners[player].Alive;
    public int ScoreOf(int player) => runners[player].Score;
    public int ShardsOf(int player) => runners[player].Shards;
    public int TowersReceived(int player) => runners[player].TowersReceived;
    public bool Running => introLeft == 0 && roundOverAt < 0 && runners.All(r => r.Alive);

    private void NewRound()
    {
        var seed = random.Next();
        for (var i = 0; i < runners.Length; i++) runners[i] = new Runner(i, new Lane(Duel ? 32 : 64, seed));
        introLeft = IntroTicks;
        roundOverAt = -1;
        roundWinner = -1;
    }

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => ReadPlayer(runners[0], console);

    // The lane faces player 2, so their stick needs no turning round: up is up from where they sit.
    public void Handle2PInput(IPlayerConsole console)
    {
        if (Duel) ReadPlayer(runners[1], console);
    }

    private void ReadPlayer(Runner r, IPlayerConsole console)
    {
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        var jump = buttons.IsGreenPushed() || stick.IsUp();
        var flip = buttons.IsBluePushed() || stick.IsDown();
        var dash = buttons.IsRedPushed();
        if (jump && !r.JumpWas) r.PendingJump = true;
        if (flip && !r.FlipWas) r.PendingFlip = true;
        if (dash && !r.DashWas) r.PendingDash = true;
        r.Hold = jump;
        r.JumpWas = jump;
        r.FlipWas = flip;
        r.DashWas = dash;

        // Green: on a surface. Blue: a flip is ready. Red: a dash is charged.
        // Written only when they change (each write is a slow I2C transfer), or every half second.
        var s = r.Lane.State;
        var on = r.Alive && introLeft == 0;
        var lights = (Red: on && s.Charges > 0, Green: on && s.Grounded, Blue: on && (s.Grounded || !s.FlipUsed));
        if (lights == r.LightsShown && tick - r.LightsWrittenAt < TicksPerSecond / 2) return;
        console.LightButtons(red: lights.Red, green: lights.Green, blue: lights.Blue, yellow: false);
        r.LightsShown = lights;
        r.LightsWrittenAt = tick;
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
        for (var i = 0; i < Math.Min(ticks, 8); i++) Tick();
        PlayMusic();
    }

    /// <summary>A step faster in each zone; it cuts out on a crash and comes back with the next round.</summary>
    private void PlayMusic()
    {
        if (State != GameOverState.None || roundOverAt >= 0 || runners.Any(r => !r.Alive)) return;
        music.Play(SpikeRushMusic.Rush, Math.Max(0, runners.Max(r => r.Zone)), introLeft > 0 ? 0.4f : 0.6f);
    }

    private void Tick()
    {
        tick++;
        foreach (var r in runners)
        {
            var input = new RushInput { Jump = r.PendingJump, Hold = r.Hold, Flip = r.PendingFlip, Dash = r.PendingDash };
            r.PendingJump = r.PendingFlip = r.PendingDash = false;
            TickRunner(r, introLeft > 0 || roundOverAt >= 0 ? null : input);
        }
        if (introLeft > 0) introLeft--;

        if (!Duel)
        {
            if (!runners[0].Alive && runners[0].DeadTicks > SoloEndTicks && State == GameOverState.None) State = GameOverState.EndOfGame;
            return;
        }
        if (roundOverAt < 0 && runners.Any(r => !r.Alive))
        {
            roundOverAt = tick;
            roundWinner = runners[0].Alive ? 0 : runners[1].Alive ? 1 : -1;
            if (roundWinner >= 0) wins[roundWinner]++;
        }
        if (roundOverAt < 0) return;
        if (wins.Max() >= 2)
        {
            if (tick - roundOverAt > MatchEndTicks && State == GameOverState.None)
                State = wins[0] > wins[1] ? GameOverState.Player1Wins : GameOverState.Player2Wins;
        }
        else if (tick - roundOverAt > RoundPauseTicks) NewRound();
    }

    /// <param name="input">Null while the lane is held still: the intro, or after the round.</param>
    private void TickRunner(Runner r, RushInput? input)
    {
        r.Sparks.Update();
        r.Debris.Update();
        r.Pops.Update();
        foreach (var ring in r.Rings) ring.Update();
        r.Rings.RemoveAll(ring => !ring.Active);
        if (r.Shake > 0) r.Shake--;
        if (r.Flash > 0) r.Flash--;
        if (r.Banner > 0) r.Banner--;
        if (r.Warn > 0) r.Warn--;
        if (r.Sweep > 0) r.Sweep -= 2;
        if (r.ComboTicks > 0) r.ComboTicks--;
        var lane = r.Lane;
        if (r.Zone < 0) EnterZone(r, 0);
        if (r.Stop > 0)
        {
            r.Stop--;
            return;
        }
        if (!r.Alive)
        {
            Crumble(r);
            return;
        }
        lane.Generate();   // Also during the intro, so the course is there to see.
        if (input == null) return;

        var events = new List<(StepEvent, Obstacle?)>();
        var alive = lane.Step(ref lane.State, input.Value, events);
        var s = lane.State;
        foreach (var (e, o) in events)
        {
            switch (e)
            {
                case StepEvent.Jump:
                    Sfx.Play(Sfx.Jump, 0.8f);
                    for (var i = 0; i < 4; i++)
                        r.Sparks.Add(Lane.RunnerX + 1 + i, s.Grav > 0 ? s.Y + 4 : s.Y - 1, (i - 1.5f) * 0.2f, 0.15f * s.Grav, Color.FromArgb(154, 147, 184), 10);
                    break;
                case StepEvent.Land:
                    Sfx.Play(Sfx.Land, 0.5f);
                    for (var i = 0; i < 6; i++)
                        r.Sparks.Add(Lane.RunnerX + 2, s.Grav > 0 ? s.Y + 4 : s.Y - 1, Rand(-0.6f, 0.6f), -0.3f * s.Grav, Color.FromArgb(207, 200, 238), 12);
                    r.Shake = Math.Max(r.Shake, 3);
                    break;
                case StepEvent.Flip:
                    Sfx.Play(Sfx.Teleport, 0.8f);
                    r.Flash = 3;
                    r.FlashColor = r.Palette.Edge;
                    r.Rings.Add(new Ring(Lane.RunnerX + 2, s.Y + 2, 1.2f, 12) { Color = Color.White, AltColor = r.Palette.Edge });
                    break;
                case StepEvent.Dash:
                    Sfx.Play(Sfx.Dash);
                    r.Rings.Add(new Ring(Lane.RunnerX + 2, s.Y + 2, 1.6f, 20) { Color = Color.White, AltColor = Pink });
                    r.Shake = 6;
                    break;
                case StepEvent.Smash:
                    Smash(r, o!);
                    break;
            }
        }
        if (!alive)
        {
            Crash(r);
            return;
        }

        var x0 = s.Cam + Lane.RunnerX;
        var x1 = x0 + Lane.RunnerSize;
        foreach (var o in lane.Obstacles)
        {
            if (o.Gone) continue;
            if (o.Kind == ObstacleKind.Shard)
            {
                if (Math.Abs(o.X + 1 - (x0 + 2)) < 3.5f && Math.Abs(o.Y - (s.Y + 2)) < 3.5f)
                {
                    o.Gone = true;
                    CollectShard(r);
                }
                continue;
            }
            if (o.Kind is not (ObstacleKind.Spike or ObstacleKind.Saw)) continue;
            var right = o.X + o.Width;
            if (right >= x0 - 1 && o.X <= x1 + 1)
            {
                float gap;
                if (o.Kind == ObstacleKind.Spike)
                {
                    var b = Lane.SpikeBox(o);
                    gap = Math.Max(b.Y0 - (s.Y + 4), s.Y - b.Y1);
                }
                else
                {
                    var cy = lane.SawY(o, s.Ticks);
                    gap = Math.Max(Math.Abs(cy - (s.Y + 2)) - 2, Math.Abs(o.X + 3 - (x0 + 2)) - 2) - 3;
                }
                o.MinGap = Math.Min(o.MinGap, gap);
            }
            if (right < x0 && !o.Passed)
            {
                o.Passed = true;
                if (o.MinGap is <= 1.5f and >= -0.5f) NearMiss(r);
            }
        }

        var zone = lane.ZoneIndex;
        if (zone != r.Zone) EnterZone(r, zone);
        if (s.Ticks % 2 == 0)
        {
            r.Trail.Add((s.Cam + Lane.RunnerX, s.Y, s.DashTicks > 0));
            if (r.Trail.Count > 7) r.Trail.RemoveAt(0);
        }
        lane.Prune();
    }

    private void EnterZone(Runner r, int zone)
    {
        if (r.Zone >= 0)
        {
            r.OldPalette = r.Palette;
            r.Sweep = 64;
            r.Flash = 4;
            r.FlashColor = Lane.Zones[zone % 5].Edge;
        }
        if (r.Zone >= 0) Sfx.Play(Sfx.LevelUp);
        r.Zone = zone;
        r.Palette = Lane.Zones[zone % 5];
        r.BannerText = "ZONE " + (zone + 1) + " " + r.Palette.Name;
        r.Banner = 80;
    }

    private void CollectShard(Runner r)
    {
        r.Shards++;
        r.Bonus += 10;
        Sfx.Play(Sfx.Pickup, 0.9f, 1 + 0.15f * (r.Shards % 3));
        var s = r.Lane.State;
        for (var i = 0; i < 6; i++) r.Sparks.Add(Lane.RunnerX + 2, s.Y + 2, Rand(-0.7f, 0.7f), Rand(-0.7f, 0.7f), Shard, 18);
        if (r.Shards % 3 != 0)
        {
            Pop(r, "+10", Color.White);
            return;
        }
        r.Lane.State.Charges = Math.Min(3, s.Charges + 1);
        Pop(r, "DASH+", Shard);
        Sfx.Play(Sfx.PowerUp, 0.8f);
        if (!Duel) return;
        var rival = runners[1 - r.Id];
        for (var i = 0; i < 10; i++) r.Sparks.Add(Lane.RunnerX + 2, s.Y + 2, Rand(2, 4), Rand(-0.75f, 0.75f), Shard, 30);
        if (!rival.Alive) return;
        rival.Lane.AddTower(tick);
        rival.TowersReceived++;
        rival.Warn = 50;
        Sfx.Play(Sfx.Warning, 0.8f);
    }

    private void NearMiss(Runner r)
    {
        r.Combo = r.ComboTicks > 0 ? r.Combo + 1 : 1;
        r.ComboTicks = 90;
        r.Bonus += 25 * r.Combo;
        Sfx.Play(Sfx.Combo, pitch: 0.9f + 0.1f * Math.Min(r.Combo, 8));
        Pop(r, r.Combo > 1 ? "CLOSE X" + r.Combo : "CLOSE", Shard);
        var s = r.Lane.State;
        for (var i = 0; i < 8; i++) r.Sparks.Add(Lane.RunnerX + 2, s.Y + 2, Rand(-0.9f, 0.9f), Rand(-0.9f, 0.9f), Color.White, 16);
    }

    private void Smash(Runner r, Obstacle o)
    {
        var lane = r.Lane;
        var sx = o.X - lane.State.Cam;
        var color = o.Kind == ObstacleKind.Block ? r.Palette.Ground : o.Kind == ObstacleKind.Saw ? Color.FromArgb(221, 221, 221) : o.Tower ? Pink : r.Palette.Spike;
        var cy = o.Kind == ObstacleKind.Saw ? lane.SawY(o, lane.State.Ticks)
            : o.Kind == ObstacleKind.Block ? lane.FloorY - o.H / 2f
            : o.Ceil ? o.Base + 2 : o.Base - 2;
        for (var i = 0; i < 16; i++)
            r.Debris.Add(sx + Rand(0, o.Width), cy + Rand(-2, 2), Rand(1, 2.5f), Rand(-0.8f, 0.8f), i % 3 == 0 ? Color.White : color, (int)Rand(20, 36));
        r.Bonus += 50;
        Sfx.Play(Sfx.Break);
        r.Pops.Add("+50", sx + 3, cy - 6, Color.White, 36);
        r.Shake = Math.Max(r.Shake, 5);
    }

    private void Crash(Runner r)
    {
        var s = r.Lane.State;
        r.Alive = false;
        Sfx.Play(Sfx.Crash, 0.8f);
        r.Stop = 10;
        r.Shake = 16;
        r.Flash = 6;
        r.FlashColor = Color.White;
        for (var y = 0; y < 4; y++)
        for (var x = 0; x < 4; x++)
            r.Debris.Add(Lane.RunnerX + x, s.Y + y, (x - 1.5f) * 0.5f + Rand(-0.5f, 0.5f), (y - 1.5f) * 0.5f - 0.6f * s.Grav,
                y == 0 ? Color.White : RunnerColor, (int)Rand(30, 60));
    }

    // After a crash the course crumbles away, column by column, outward from the runner.
    private void Crumble(Runner r)
    {
        r.DeadTicks++;
        var radius = r.DeadTicks * 1.1f;
        for (var x = 0; x < 64; x++)
        {
            if (r.Dissolved[x] || Math.Abs(x - Lane.RunnerX - 2) >= radius) continue;
            r.Dissolved[x] = true;
            var color = PaletteAt(r, x).Ground;
            for (var i = 0; i < 2; i++) r.Debris.Add(x, r.Lane.FloorY + i, 0, Rand(0, 0.5f), color, 40);
        }
    }

    private void Pop(Runner r, string text, Color color) =>
        r.Pops.Add(text, Lane.RunnerX + 2, r.Lane.State.Y - 4 * r.Lane.State.Grav, color, 40);

    private float Rand(float min, float max) => min + (float)random.NextDouble() * (max - min);

    private static Zone PaletteAt(Runner r, int x) => r.Sweep > 0 && x < r.Sweep ? r.OldPalette : r.Palette;

    // ---------- Drawing ----------

    public void Draw(IDisplay display)
    {
        foreach (var r in runners) DrawRunner(display, r);
        if (Duel)
            for (var x = 0; x < 64; x += 2)
                display.SetPixel(x, 31, Color.FromArgb(42, 35, 66));
    }

    private void DrawRunner(IDisplay display, Runner r)
    {
        var lane = r.Lane;
        var s = lane.State;
        var cam = s.Cam;
        var amplitude = r.Shake > 8 ? 2 : 1;
        var view = new LaneView(display, r.Id, Duel, lane.Height)
        {
            OffsetX = r.Shake > 0 ? random.Next(-amplitude, amplitude + 1) : 0,
            OffsetY = r.Shake > 0 ? random.Next(-1, 2) * (r.Shake > 8 ? 1 : 0) : 0,
        };
        var hud = new LaneView(display, r.Id, Duel, lane.Height);

        if (r.Flash > 0) hud.DrawRectangle(0, 0, 64, lane.Height, ColorFx.Dim(r.FlashColor, 0.08f * r.Flash), ColorFx.Dim(r.FlashColor, 0.08f * r.Flash));

        // A far skyline and speed streaks.
        for (var x = 0; x < 64; x++)
        {
            var wx = (int)((cam * 0.25f + x) / 6);
            var h = 3 + wx * 7919 % 11;
            var color = ColorFx.Dim(PaletteAt(r, x).Ground, 0.16f);
            for (var y = 0; y < h; y++) view.SetPixel(x, lane.FloorY - 1 - y, color);
        }
        var speed = Lane.SpeedAt(Math.Max(0, r.Zone));
        for (var i = 0; i < Math.Min(15, 5 + Math.Max(0, r.Zone) * 2); i++)
        {
            var seed = i * 97 + r.Id * 13;
            var y = lane.CeilY + 3 + seed * 31 % (lane.FloorY - lane.CeilY - 5);
            var x = 63 - (int)((cam * 1.6f + seed * 17) % 90);
            var length = (int)MathF.Round(2 + speed * 2);
            for (var k = 0; k < length; k++) view.SetPixel(x + k, y, ColorFx.Dim(Color.White, 0.12f + 0.03f * k));
        }

        // Ceiling and floor; the edges pulse on the beat.
        var beat = music.Beat % 1 < 0.12 && r.Alive;
        for (var x = 0; x < 64; x++)
        {
            if (!r.Alive && r.Dissolved[x]) continue;
            var p = PaletteAt(r, x);
            var wx = cam + x;
            view.SetPixel(x, lane.CeilY, beat ? Color.White : p.Edge);
            view.SetPixel(x, lane.CeilY - 1, ColorFx.Dim(p.Ground, 0.6f));
            if (lane.InPit(wx, wx + 1))
            {
                view.SetPixel(x, lane.Height - 1, ColorFx.Dim(Pink, 0.35f + 0.15f * MathF.Sin(tick * 0.2f + x)));
                continue;
            }
            view.SetPixel(x, lane.FloorY, beat ? Color.White : p.Edge);
            for (var y = lane.FloorY + 1; y < lane.Height; y++)
                view.SetPixel(x, y, ((int)wx + y) % 4 == 0 ? ColorFx.Dim(p.Ground, 0.8f) : ColorFx.Dim(p.Ground, 0.45f));
        }

        foreach (var o in lane.Obstacles) DrawObstacle(view, r, o);

        if (r.Alive)
        {
            for (var i = 0; i < r.Trail.Count; i++)
            {
                var (wx, ty, dash) = r.Trail[i];
                var f = (i + 1f) / r.Trail.Count;
                var color = dash ? ColorFx.Dim(Pink, 0.25f + 0.5f * f) : ColorFx.Dim(RunnerColor, 0.08f + 0.25f * f);
                view.DrawRectangle((int)MathF.Round(wx - cam), (int)MathF.Round(ty), 4, 4, color, color);
            }
            var y = (int)MathF.Round(s.Y);
            var body = s.DashTicks > 0 ? (tick % 8 < 4 ? Pink : Color.White) : RunnerColor;
            view.DrawRectangle(Lane.RunnerX, y, 4, 4, body, body);
            for (var i = 0; i < 4; i++) view.SetPixel(Lane.RunnerX + i, s.Grav > 0 ? y : y + 3, RunnerTop);
            view.SetPixel(Lane.RunnerX + 3, s.Grav > 0 ? y + 1 : y + 2, Eye);
        }

        r.Sparks.Draw(view);
        r.Debris.Draw(view);
        foreach (var ring in r.Rings) ring.Draw(view);
        r.Pops.Draw(view);
        DrawHud(hud, r);
    }

    private static readonly string[] SpikeRows = { "..#..", ".###.", ".###.", "#####" };
    private static readonly string[] TowerRows = { ".#.", ".#.", "###", "###", "###", "###", "###" };

    private void DrawObstacle(IDisplay view, Runner r, Obstacle o)
    {
        if (o.Gone) return;
        var lane = r.Lane;
        var x = (int)MathF.Round(o.X - lane.State.Cam);
        if (x > 66 || x < -14) return;
        if (!r.Alive && r.Dissolved[Math.Clamp(x + 2, 0, 63)]) return;
        switch (o.Kind)
        {
            case ObstacleKind.Spike:
                var pattern = o.Tower ? TowerRows : SpikeRows;
                var rows = o.Tower ? (int)MathF.Ceiling(pattern.Length * Math.Min(1f, (tick - o.Born) / 12f)) : pattern.Length;
                for (var row = 0; row < rows; row++)
                {
                    var line = pattern[pattern.Length - 1 - row];
                    var color = row == pattern.Length - 1 ? Color.White : o.Tower ? Pink : r.Palette.Spike;
                    for (var k = 0; k < line.Length; k++)
                        if (line[k] == '#') view.SetPixel(x + k, o.Ceil ? o.Base + row : o.Base - row, color);
                }
                break;
            case ObstacleKind.Block:
                var top = lane.FloorY - o.H;
                var fill = ColorFx.Dim(r.Palette.Ground, 0.85f);
                view.DrawRectangle(x, top, o.W, o.H, fill, fill);
                for (var i = 0; i < o.W; i++) view.SetPixel(x + i, top, r.Palette.Edge);
                break;
            case ObstacleKind.Saw:
                var cy = lane.SawY(o, lane.State.Ticks);
                for (var y = lane.CeilY + 1; y < lane.FloorY; y += 3) view.SetPixel(x + 3, y, ColorFx.Dim(Color.White, 0.12f));
                for (var a = 0; a < 16; a++)
                {
                    var angle = a * MathF.PI / 8 + lane.State.Ticks * 0.3f;
                    view.SetPixel((int)MathF.Round(x + 3 + MathF.Cos(angle) * 3), (int)MathF.Round(cy + MathF.Sin(angle) * 3),
                        a % 2 == 0 ? Color.FromArgb(143, 143, 163) : Color.White);
                }
                view.SetPixel(x + 3, (int)MathF.Round(cy), Color.FromArgb(58, 58, 72));
                break;
            case ObstacleKind.Shard:
                var sy = (int)MathF.Round(o.Y);
                var twinkle = (tick >> 3) % 2 == 0;
                view.SetPixel(x + 1, sy, Color.White);
                view.SetPixel(x, sy, Shard);
                view.SetPixel(x + 2, sy, Shard);
                view.SetPixel(x + 1, sy - 1, twinkle ? Color.White : Shard);
                view.SetPixel(x + 1, sy + 1, Shard);
                break;
        }
    }

    private void DrawHud(IDisplay hud, Runner r)
    {
        var lane = r.Lane;
        var s = lane.State;
        hud.DrawRectangle(0, 0, 64, lane.CeilY - 1, Color.Black, Color.Black);
        TinyFont.Draw(hud, 1, 0, Color.White, r.Score.ToString());
        for (var i = 0; i < 3; i++)
        {
            var color = i < s.Charges ? DashRed : DashEmpty;
            hud.DrawRectangle(52 + i * 4, 1, 3, 3, color, color);
        }
        for (var i = 0; i < r.Shards % 3; i++) hud.SetPixel(48, 1 + i * 2, Shard);
        if (Duel)
            for (var i = 0; i < 2; i++)
            {
                var color = i < wins[r.Id] ? Shard : PipEmpty;
                hud.DrawRectangle(38 + i * 4, 1, 3, 3, color, color);
            }
        var mid = (lane.CeilY + lane.FloorY) / 2 - 2;
        if (r.Warn > 0 && tick % 16 < 10) TinyFont.Draw(hud, 60, mid, Pink, "!");

        var blink = tick % 20 < 12;
        if (introLeft > 0)
            Band(hud, mid, introLeft > 25 ? (Duel && roundOverAt < 0 && (wins[0] > 0 || wins[1] > 0) ? (wins[0] == 1 && wins[1] == 1 ? "DECIDER" : "ROUND " + (wins[0] + wins[1] + 1)) : "READY") : "GO!",
                introLeft > 25 ? Color.White : Shard);
        else if (r.Banner > 0 && r.Alive) Band(hud, lane.CeilY + 4, r.BannerText, blink ? Color.White : Shard);

        if (!Duel && !r.Alive && r.DeadTicks > 4)
        {
            Band(hud, mid - 8, "CRASH", blink ? Pink : Color.White);
            if (r.DeadTicks > 40)
            {
                Band(hud, mid + 1, lane.Distance + " M", Color.White);
                Band(hud, mid + 10, r.Score + " PTS", Shard);
            }
        }
        if (Duel && roundOverAt >= 0 && tick - roundOverAt > 30)
        {
            var champion = wins.Max() >= 2;
            var won = roundWinner == r.Id;
            var text = roundWinner < 0 ? "DRAW" : won ? (champion ? "CHAMPION" : "ROUND WON") : champion ? "BEATEN" : "ROUND LOST";
            Band(hud, mid, text, roundWinner < 0 ? Color.White : won ? Shard : Pink);
        }
    }

    private static void Band(IDisplay hud, int y, string text, Color color)
    {
        hud.DrawRectangle(0, y - 2, 64, 9, Color.Black, Color.Black);
        TinyFont.DrawCentered(hud, 32, y, color, text);
    }

    /// <summary>One player: their lane, their effects, their buttons.</summary>
    private class Runner
    {
        public Runner(int id, Lane lane)
        {
            Id = id;
            Lane = lane;
        }

        public int Id { get; }
        public Lane Lane { get; }
        public bool Alive = true;
        public int DeadTicks, Shards, Bonus, Combo, ComboTicks, TowersReceived;
        public int Score => Lane.Distance + Bonus;

        // Input, latched between frames and used on the next tick.
        public bool PendingJump, PendingFlip, PendingDash, Hold, JumpWas, FlipWas, DashWas;
        public (bool Red, bool Green, bool Blue) LightsShown;
        public int LightsWrittenAt = -100;

        // Effects.
        public readonly Particles Sparks = new(gravity: 0);
        public readonly Particles Debris = new(gravity: 0.08f);
        public readonly FloatingText Pops = new();
        public readonly List<Ring> Rings = new();
        public readonly List<(float X, float Y, bool Dash)> Trail = new();
        public readonly bool[] Dissolved = new bool[64];
        public int Shake, Stop, Flash, Banner, Warn, Sweep, Zone = -1;
        public Color FlashColor = Color.White;
        public string BannerText = "";
        public Zone Palette = Lane.Zones[0], OldPalette = Lane.Zones[0];
    }
}
