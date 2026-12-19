using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using Core.Scores;
using Core.Sounds;
using Stacker.Bits;

namespace Stacker;

public enum StackerMode
{
    /// <summary>One tower on the whole panel, as high as you can go.</summary>
    Solo,
    /// <summary>Two towers side by side, one facing each seat. First to 40 floors, or the last one standing.</summary>
    Duel,
}

/// <summary>
/// Stacker: a row slides back and forth above the tower and Green drops it. Whatever hangs over the
/// floor below shears off; miss it completely and the tower is done. A drop within a pixel is perfect
/// and keeps the row's width; from the third perfect in a row the row grows back, and every fifth
/// perfect earns a brace (Yellow) that halves the next row's speed. Every 15 floors the sky changes and
/// adds a hazard: clouds in front, an eased jetstream, then orbit, where the row's signal drops out.
/// In a duel, every third perfect in a streak sends a gust that speeds up the rival's row.
///
/// Runs in fixed 60-per-second ticks timed by a clock. A drop lands where the row was last drawn,
/// and the perfect window widens to half the distance the row moves between frames, so a slow frame
/// rate on the box never makes perfects impossible.
/// </summary>
public class StackerGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed, IHoldYellowToPause
{
    public const int TicksPerSecond = Tower.TicksPerSecond;
    public const int DuelTarget = 40;
    private const double TickMs = 1000.0 / TicksPerSecond;
    private const int IntroTicks = 80, RevealStart = 45, RevealTicks = 70, SoloEndTicks = 360, DuelEndTicks = 260;

    private static readonly Color Gold = Color.FromArgb(255, 205, 70);
    private static readonly Color Ice = Color.FromArgb(200, 240, 255);
    private static readonly Color GustBlue = Color.FromArgb(120, 220, 255);
    private static readonly Color Coral = Color.FromArgb(255, 106, 77);
    private static readonly Color Mint = Color.FromArgb(110, 255, 190);
    private static readonly (float Floor, int R, int G, int B)[] SkyStops =
    {
        (0, 58, 22, 48), (9, 44, 20, 64), (16, 26, 34, 84), (28, 32, 62, 110), (38, 16, 28, 76), (47, 6, 8, 30), (58, 1, 1, 6),
    };

    private readonly StackerMode mode;
    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly Player[] players;
    private readonly int bestBefore;
    private double lastMs = double.NaN, accumulatedMs;
    private readonly MusicLoop music = new();
    private int tick, introLeft = IntroTicks, matchOverAt = -1, winner = -1;

    public StackerGame(StackerMode mode = StackerMode.Solo, Func<double>? clockMs = null, Random? random = null, int? best = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        var width = Duel ? 32 : 64;
        players = Enumerable.Range(0, Duel ? 2 : 1).Select(i => new Player(i, new Tower(width), this.random.Next())).ToArray();
        bestBefore = best ?? LoadBest();
    }

    private bool Duel => mode == StackerMode.Duel;

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => "stacker-1p";
    public string HighScoreTitle => "STACKER";
    /// <summary>Floors climbed. The duel has no table: a score of 0 never qualifies.</summary>
    public int FinalScore => Duel ? 0 : players[0].Tower.Floors;

    // Read-only views, for tests and tools.
    public int Ticks => tick;
    public Tower TowerOf(int player) => players[player].Tower;
    public bool IsOver(int player) => players[player].Over;
    public bool Missed(int player) => players[player].Missed;
    public float SeenX(int player) => players[player].SeenX ?? players[player].Tower.X;
    public int Winner => winner;
    public bool Running => introLeft == 0 && players.All(p => !p.Over);

    private int LoadBest()
    {
        try
        {
            return HighScoreTable.Load(HighScoreKey).Entries.Select(e => e.Score).DefaultIfEmpty(0).Max();
        }
        catch
        {
            return 0;
        }
    }

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => ReadPlayer(players[0], console);

    public void Handle2PInput(IPlayerConsole console)
    {
        if (Duel) ReadPlayer(players[1], console);
    }

    private void ReadPlayer(Player p, IPlayerConsole console)
    {
        var buttons = console.ReadButtons();
        var green = buttons.IsGreenPushed();
        var yellow = buttons.IsYellowPushed();
        if (green && !p.GreenWas) p.PendingDrop = true;
        if (yellow && !p.YellowWas) p.PendingBrace = true;
        p.GreenWas = green;
        p.YellowWas = yellow;

        // Written only when they change (each write is a slow I2C transfer), or every half second.
        var t = p.Tower;
        var on = !p.Over && introLeft == 0;
        var lights = (Red: false, Green: on && (t.Streak < 3 || tick % 20 < 12), Blue: false, Yellow: on && t.Braces > 0);
        if (!Duel && p.Over && p.OverTicks > RevealStart + RevealTicks) lights.Green = tick % 30 < 15;
        if (p.PerfectLights > 0) lights = (true, true, true, true);
        else if (p.ChaseTicks > 0)
        {
            var k = tick / 7 % 4;
            lights = (k == 2, k == 0, k == 1, k == 3);
        }
        if (lights == p.LightsShown && tick - p.LightsWrittenAt < TicksPerSecond / 2) return;
        console.LightButtons(red: lights.Red, green: lights.Green, blue: lights.Blue, yellow: lights.Yellow);
        p.LightsShown = lights;
        p.LightsWrittenAt = tick;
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

    /// <summary>Faster in each zone, by the taller tower; silent once a tower is finished.</summary>
    private void PlayMusic()
    {
        if (matchOverAt >= 0 || players.Any(p => p.Over)) return;
        music.Play(StackerMusic.Climb, players.Max(p => p.Tower.Zone), introLeft > 0 ? 0.4f : 0.6f);
    }

    private void Tick()
    {
        tick++;
        foreach (var p in players) TickPlayer(p);
        if (introLeft > 0) introLeft--;

        if (!Duel)
        {
            var p = players[0];
            var canFinish = p.OverTicks > RevealStart + RevealTicks + 20;
            if (p.Over && State == GameOverState.None && (p.OverTicks > SoloEndTicks || (canFinish && p.FinishPressed)))
                State = GameOverState.EndOfGame;
            return;
        }

        if (matchOverAt < 0)
        {
            var reached = players.Select(p => p.Tower.Floors >= DuelTarget).ToArray();
            var missed = players.Select(p => p.Missed).ToArray();
            int? result = reached[0] || reached[1] ? (reached[0] && reached[1] ? -1 : reached[0] ? 0 : 1)
                : missed[0] || missed[1] ? (missed[0] && missed[1] ? -1 : missed[0] ? 1 : 0)
                : null;
            if (result != null)
            {
                winner = result.Value;
                matchOverAt = tick;
                foreach (var p in players) EndTower(p);
            }
        }
        else if (tick - matchOverAt > DuelEndTicks && State == GameOverState.None)
            State = winner == 0 ? GameOverState.Player1Wins : winner == 1 ? GameOverState.Player2Wins : GameOverState.Draw;
    }

    private void TickPlayer(Player p)
    {
        var t = p.Tower;
        if (p.Stop > 0)
        {
            // Hit-stop: everything holds for a moment after a perfect.
            p.Stop--;
            return;
        }
        p.Sparks.Update();
        p.Debris.Update();
        p.Pops.Update();
        p.Sweep.Update();
        foreach (var ring in p.Rings) ring.Update();
        p.Rings.RemoveAll(r => !r.Active);
        if (p.Shake > 0) p.Shake--;
        if (p.FlashTicks > 0) p.FlashTicks--;
        if (p.PerfectLights > 0) p.PerfectLights--;
        if (p.ChaseTicks > 0) p.ChaseTicks--;
        UpdateFalling(p);

        if (p.Over)
        {
            p.FinishPressed |= p.PendingDrop;
            p.PendingDrop = p.PendingBrace = false;
            p.OverTicks++;
            var fit = Math.Min(1f, 44f / (t.Rows.Count * Tower.RowHeight + 2));
            var k = Math.Clamp((p.OverTicks - RevealStart) / (float)RevealTicks, 0, 1);
            var e = k * k * (3 - 2 * k);
            p.Scale = 1 + (fit - 1) * e;
            p.Cam = p.Cam0 * (1 - e);
            return;
        }

        if (introLeft > 0)
        {
            p.PendingDrop = p.PendingBrace = false;
            return;
        }
        if (p.PendingBrace && t.UseBrace())
        {
            p.Pops.Add("BRACED", t.Width / 2f, 24, Ice, 40);
            Sfx.Play(Sfx.Clang);
            p.ChaseTicks = 0;
        }
        if (p.PendingDrop && t.RowTicks > 6) Drop(p);
        p.PendingDrop = p.PendingBrace = false;
        if (p.Over) return;
        t.Step();

        var target = Math.Max(0, t.Rows.Count * Tower.RowHeight + 3 - 42);
        p.Cam += (target - p.Cam) * 0.1f;
    }

    private void Drop(Player p)
    {
        var t = p.Tower;
        var seen = (int)MathF.Round(p.SeenX ?? t.X);
        var tolerance = Math.Clamp((int)MathF.Ceiling(p.SeenStep / 2), 1, 5);
        var floorY = t.Rows.Count * Tower.RowHeight;
        var hue = Tower.HueOf(t.Rows.Count);
        var dir = t.Dir;
        var r = t.Drop(seen, tolerance);
        p.SeenX = null;
        p.PrevDrawX = null;
        p.LastDrawn = null;
        p.Trail.Clear();
        var rise = 1 + 0.045f * (t.Rows.Count % 24);   // Each placed row sounds a little higher.

        switch (r.Kind)
        {
            case DropKind.Miss:
                p.Falling.Add(new Falling(r.CutX, floorY, r.CutWidth, dir * 0.3f, Hsl(hue, 0.85f, 0.55f)));
                p.Shake = 16;
                p.Missed = true;
                Sfx.Play(Sfx.Miss);
                if (!Duel) EndTower(p);
                return;
            case DropKind.Cut:
                var outward = r.CutX < r.X ? -0.22f : 0.22f;
                p.Falling.Add(new Falling(r.CutX, floorY, r.CutWidth, outward, Hsl(hue, 0.85f, 0.55f)));
                if (r.CutWidth >= 4) p.Shake = 4;
                Sfx.Play(Sfx.Place, 0.9f, rise);
                if (r.CutWidth >= 4) Sfx.Play(Sfx.Break, 0.5f);
                break;
            case DropKind.Perfect:
                var cx = p.Sx(r.X + r.Width / 2f);
                var cy = p.Sy(floorY + 1.5f);
                p.FlashRow = t.Rows.Count - 1;
                p.FlashTicks = 10;
                p.Stop = 4;
                p.PerfectLights = 8;
                Sfx.Play(Sfx.Match, pitch: rise);
                if (r.Streak >= 2) Sfx.Play(Sfx.Combo, 0.8f, 1 + 0.06f * Math.Min(r.Streak, 8));
                if (r.EarnedBrace) Sfx.Play(Sfx.Pickup);
                p.Rings.Add(new Ring(cx, cy, 0.7f, r.Width * 0.6f + 5) { Color = Color.White, AltColor = Hsl(hue, 0.9f, 0.7f) });
                for (var i = 0; i < 10; i++)
                    p.Sparks.Add(p.Sx(r.X + Rand(0, r.Width)), cy - 2, Rand(-0.25f, 0.25f), Rand(-1.1f, -0.4f), Color.FromArgb(255, 240, 200), (int)Rand(16, 34));
                p.Pops.Add(r.Streak >= 2 ? "X" + r.Streak : "PERFECT", t.Width / 2f, 15, Color.White, 40);
                if (r.Grew) p.Pops.Add("GROW", t.Width / 2f, 31, Mint, 40);
                if (r.EarnedBrace) p.Pops.Add("BRACE+", t.Width / 2f, 23, Gold, 60);
                if (Duel && r.Streak % 3 == 0)
                {
                    var rival = players[1 - p.Id];
                    if (!rival.Over)
                    {
                        rival.Tower.GustTicks = 4 * TicksPerSecond;
                        rival.Pops.Add("GUST", rival.Tower.Width / 2f, 38, GustBlue, 60);
                        rival.GustsReceived++;
                        Sfx.Play(Sfx.Whoosh);
                    }
                }
                break;
        }

        if (r.NewZone)
        {
            p.Sweep.Start(66, -6, 45);
            var name = Tower.ZoneNames[t.Zone];
            if (TinyFont.Width(name) > t.Width) name = name[..3];
            p.Pops.Add(name, t.Width / 2f, 30, Gold, 90);
            p.ChaseTicks = 60;
            Sfx.Play(Sfx.LevelUp);
        }
    }

    private void EndTower(Player p)
    {
        if (p.Over) return;
        p.Over = true;
        p.OverTicks = 0;
        p.Cam0 = p.Cam;
    }

    private void UpdateFalling(Player p)
    {
        var orbit = p.Tower.Zone == 3;
        var gravity = orbit ? 0.012f : 0.06f;
        p.Debris.Gravity = orbit ? 0.012f : 0.06f;
        for (var i = p.Falling.Count - 1; i >= 0; i--)
        {
            var f = p.Falling[i];
            f.Vy -= gravity;
            f.Y += f.Vy;
            f.X += f.Vx;
            f.Ticks++;
            if (f.Ticks < (orbit ? 60 : 26) && f.Y > 0) continue;
            // Burst into loose pixels where it is now.
            var x = (int)MathF.Round(p.Sx(f.X));
            var y = (int)MathF.Round(p.Sy(Math.Max(0, f.Y) + Tower.RowHeight));
            p.Debris.Shatter(x, y, Math.Max(1, (int)MathF.Round(f.Width * p.Scale)), Tower.RowHeight, f.Color, f.Vx * 3);
            p.Falling.RemoveAt(i);
        }
    }

    private float Rand(float min, float max) => min + (float)random.NextDouble() * (max - min);

    // ---------- Drawing ----------

    public void Draw(IDisplay display)
    {
        foreach (var p in players)
        {
            DrawPlayer(p);
            p.Canvas.CopyTo(display, p.Id * 32, p.Id == 1);
        }
    }

    private void DrawPlayer(Player p)
    {
        var c = p.Canvas;
        var t = p.Tower;
        var w = t.Width;
        c.Clear();
        c.OffsetX = c.OffsetY = 0;
        var s = p.Scale;
        var cam = s >= 0.999f ? MathF.Round(p.Cam) : p.Cam;
        var cx = w / 2f;

        // The sky follows the altitude; stars come out above the jetstream.
        for (var y = 0; y < 64; y++)
        {
            var wy = cam + (64 - y - 0.5f) / s;
            var sky = Sky(wy / Tower.RowHeight);
            var stars = Math.Clamp((wy / Tower.RowHeight - 44) / 12, 0, 1);
            for (var x = 0; x < w; x++)
            {
                var col = sky;
                if (stars > 0)
                {
                    var h = Hash((int)MathF.Floor(cx + (x + 0.5f - cx) / s) + p.Id * 101, (int)MathF.Floor(wy));
                    if (h < 0.03f)
                    {
                        var tw = stars * (150 + 100 * MathF.Sin(tick * 0.05f + h * 900));
                        col = Color.FromArgb(Clamp255(col.R + tw), Clamp255(col.G + tw), Clamp255(col.B + tw * 1.1f));
                    }
                }
                c.SetPixel(x, y, col);
            }
        }

        if (p.Shake > 0)
        {
            var amplitude = p.Shake > 8 ? 2 : 1;
            c.OffsetX = random.Next(-amplitude, amplitude + 1);
            c.OffsetY = random.Next(-1, 2);
        }

        // Wind streaks through the jetstream band.
        foreach (var k in p.Streaks)
        {
            var span = w + k.Length * 2;
            var x = (k.Offset + tick * k.Speed) % span - k.Length;
            WorldRect(p, x, k.Y, k.Length, 1, Color.FromArgb(90, 170, 230), 0.45f);
        }

        // The city round the plinth.
        foreach (var b in p.City)
        {
            WorldRect(p, b.X, 0, b.Width, b.Height, Color.FromArgb(22, 12, 30));
            foreach (var (wx, wy) in b.Windows)
                if (MathF.Sin(tick * 0.005f + wx * 3.1f + wy * 7.7f) > -0.85f)
                    WorldRect(p, wx, wy, 1, 1, Color.FromArgb(200, 140, 60), 0.75f);
        }

        // The tower: each floor lit on top and shaded below.
        for (var i = 0; i < t.Rows.Count; i++)
        {
            var row = t.Rows[i];
            var wy = i * Tower.RowHeight;
            if (p.Sy(wy, cam) < 0 || p.Sy(wy + Tower.RowHeight, cam) > 64) continue;
            Color light, mid, dark;
            if (row.Plinth)
            {
                light = Color.FromArgb(150, 140, 150);
                mid = Color.FromArgb(100, 92, 104);
                dark = Color.FromArgb(64, 58, 70);
            }
            else
            {
                light = Hsl(row.Hue, 0.9f, 0.68f);
                mid = Hsl(row.Hue, 0.85f, 0.52f);
                dark = Hsl(row.Hue, 0.8f, 0.34f);
            }
            if (p.FlashTicks > 0 && p.FlashRow == i)
            {
                var f = p.FlashTicks / 10f;
                light = Mix(light, Color.White, f);
                mid = Mix(mid, Color.White, f);
                dark = Mix(dark, Color.White, f);
            }
            if (s > 0.99f)
            {
                WorldRect(p, row.X, wy + 2, row.Width, 1, light);
                WorldRect(p, row.X, wy + 1, row.Width, 1, mid);
                WorldRect(p, row.X, wy, row.Width, 1, dark);
                if (i == t.Rows.Count - 1 && t.Streak >= 3 && tick % 20 < 10 && !p.Over)
                {
                    WorldRect(p, row.X, wy + 2, 1, 1, Color.White);
                    WorldRect(p, row.X + row.Width - 1, wy + 2, 1, 1, Color.White);
                }
            }
            else WorldRect(p, row.X, wy, row.Width, Tower.RowHeight, mid);
        }

        // The sliding row, with a short trail. It remembers where it was drawn: that's where a drop lands.
        if (!p.Over)
        {
            var wy = t.Rows.Count * Tower.RowHeight;
            var x = (int)MathF.Round(t.X);
            var col = Hsl(Tower.HueOf(t.Rows.Count), 0.9f, 0.6f);
            if (t.Braced) col = Ice;
            if (t.GustTicks > 0 && tick / 6 % 2 == 0) col = GustBlue;
            if (t.RowWidth <= Math.Max(2, (int)MathF.Round(w * 0.05f)))
                col = Mix(col, Color.FromArgb(255, 30, 30), (MathF.Sin(tick * 0.25f) + 1) / 2);
            var visible = t.RowVisible;
            for (var i = 0; i < p.Trail.Count; i++)
                WorldRect(p, p.Trail[i], wy, t.RowWidth, Tower.RowHeight, col, visible ? 0.3f - i * 0.07f : 0.05f);
            if (visible)
            {
                WorldRect(p, x, wy + 2, t.RowWidth, 1, Mix(col, Color.White, 0.35f));
                WorldRect(p, x, wy, t.RowWidth, 2, col);
            }
            p.SeenStep = p.PrevDrawX == null ? 0 : Math.Abs(t.X - p.PrevDrawX.Value);
            p.PrevDrawX = t.X;
            p.SeenX = t.X;
            if (p.LastDrawn is int last && last != x)
            {
                p.Trail.Insert(0, last);
                if (p.Trail.Count > 4) p.Trail.RemoveAt(4);
            }
            p.LastDrawn = x;
        }

        foreach (var f in p.Falling) WorldRect(p, f.X, f.Y, f.Width, Tower.RowHeight, f.Color);
        p.Debris.Draw(c);
        p.Sparks.Draw(c);
        foreach (var ring in p.Rings) ring.Draw(c);

        // Clouds drift in front, hiding the row as it passes behind them.
        if (t.Floors >= 8 || p.Over)
            foreach (var k in p.Clouds)
            {
                var span = w + k.Width * 2;
                var x = ((k.Offset + tick * k.Speed) % span + span) % span - k.Width;
                for (var j = 0; j < 5; j++)
                {
                    var ww = k.Width * CloudShape[j];
                    WorldRect(p, x + (k.Width - ww) / 2, k.Y + j, ww, 1, Color.FromArgb(205, 215, 235), 0.62f);
                }
            }

        c.OffsetX = c.OffsetY = 0;
        if (p.Sweep.Active)
            for (var y = 0; y < 64; y++)
            {
                var a = p.Sweep.Intensity(y) * 0.5f;
                if (a > 0)
                    for (var x = 0; x < w; x++) c.Blend(x, y, p.Sweep.Color, a);
            }

        DrawHud(p);
    }

    private static readonly float[] CloudShape = { 0.5f, 0.85f, 1, 0.9f, 0.6f };

    private void DrawHud(Player p)
    {
        var c = p.Canvas;
        var t = p.Tower;
        var w = t.Width;
        if (!p.Over || p.OverTicks < RevealStart)
        {
            TinyFont.Draw(c, 1, 1, Color.FromArgb(220, 220, 220), t.Floors.ToString());
            if (t.Braces > 0 || t.Braced)
            {
                var pip = t.Braced ? Ice : Gold;
                c.DrawRectangle(w - 3, 1, 2, 2, pip, pip);
            }
            if (!Duel && t.Streak >= 2)
            {
                var text = "X" + t.Streak;
                TinyFont.Draw(c, w - 5 - TinyFont.Width(text), 1, Color.FromArgb(255, 230, 150), text);
            }
        }
        if (Duel)
        {
            // The race to 40, up the outside edge.
            var filled = Math.Min(64, t.Floors * 64 / DuelTarget);
            for (var y = 0; y < 64; y++)
                c.SetPixel(w - 1, 63 - y, y < filled ? Gold : Color.FromArgb(40, 30, 20));
        }
        p.Pops.Draw(c);

        if (introLeft > 0)
        {
            var text = introLeft > 25 ? "READY" : "GO!";
            Band(c, 26, text, introLeft > 25 ? Color.White : Gold);
        }

        var blink = tick % 24 < 14;
        if (!Duel && p.Over && p.OverTicks > RevealStart + RevealTicks)
        {
            c.DrawRectangle(0, 0, w, 17, Color.Black, Color.Black);
            TinyFont.DrawCentered(c, w / 2, 2, Color.White, "TOWER " + t.Floors);
            var newBest = t.Floors > bestBefore && t.Floors > 0;
            TinyFont.DrawCentered(c, w / 2, 10, Gold, newBest ? (blink ? "NEW BEST" : "") : "BEST " + bestBefore);
        }
        if (Duel && matchOverAt >= 0 && tick - matchOverAt > RevealStart + RevealTicks)
        {
            var text = winner < 0 ? "DRAW" : winner == p.Id ? "WIN" : "LOSE";
            var color = winner < 0 ? Color.White : winner == p.Id ? Mint : Coral;
            c.DrawRectangle(0, 0, w, 17, Color.Black, Color.Black);
            TinyFont.DrawCentered(c, w / 2, 2, blink || winner != p.Id ? color : Color.White, text);
            TinyFont.DrawCentered(c, w / 2, 10, Color.FromArgb(200, 200, 200), t.Floors.ToString());
        }
    }

    private static void Band(LaneCanvas c, int y, string text, Color color)
    {
        c.DrawRectangle(0, y - 2, c.Width, 9, Color.Black, Color.Black);
        TinyFont.DrawCentered(c, c.Width / 2, y, color, text);
    }

    /// <summary>Fills a rectangle given in world pixels (y up from the ground), at the lane's camera and zoom.</summary>
    private static void WorldRect(Player p, float x, float y, float width, float height, Color color, float alpha = 1)
    {
        var x0 = (int)MathF.Round(p.Sx(x));
        var x1 = (int)MathF.Round(p.Sx(x + width));
        var y0 = (int)MathF.Round(p.Sy(y + height));
        var y1 = (int)MathF.Round(p.Sy(y));
        if (width > 0 && x1 <= x0) x1 = x0 + 1;
        if (height > 0 && y1 <= y0) y1 = y0 + 1;
        for (var yy = Math.Max(-2, y0); yy < Math.Min(66, y1); yy++)
        for (var xx = Math.Max(-2, x0); xx < Math.Min(p.Tower.Width + 2, x1); xx++)
        {
            if (alpha >= 1) p.Canvas.SetPixel(xx, yy, color);
            else p.Canvas.Blend(xx, yy, color, alpha);
        }
    }

    private static Color Sky(float floor)
    {
        if (floor <= 0) return Color.FromArgb(SkyStops[0].R, SkyStops[0].G, SkyStops[0].B);
        for (var i = 1; i < SkyStops.Length; i++)
        {
            if (floor >= SkyStops[i].Floor) continue;
            var a = SkyStops[i - 1];
            var b = SkyStops[i];
            var k = (floor - a.Floor) / (b.Floor - a.Floor);
            return Color.FromArgb((int)(a.R + (b.R - a.R) * k), (int)(a.G + (b.G - a.G) * k), (int)(a.B + (b.B - a.B) * k));
        }
        var last = SkyStops[^1];
        return Color.FromArgb(last.R, last.G, last.B);
    }

    private static float Hash(int x, int y)
    {
        unchecked
        {
            var h = (uint)(x * 374761393 + y * 668265263);
            h = (h ^ (h >> 13)) * 1274126177;
            return (h ^ (h >> 16)) / 4294967296f;
        }
    }

    private static int Clamp255(float v) => (int)Math.Clamp(v, 0, 255);

    private static Color Mix(Color a, Color b, float k) =>
        Color.FromArgb(Clamp255(a.R + (b.R - a.R) * k), Clamp255(a.G + (b.G - a.G) * k), Clamp255(a.B + (b.B - a.B) * k));

    private static Color Hsl(float h, float s, float l)
    {
        h /= 360;
        float F(float n)
        {
            var k = (n + h * 12) % 12;
            return 255 * (l - s * Math.Min(l, 1 - l) * Math.Max(-1, Math.Min(Math.Min(k - 3, 9 - k), 1)));
        }
        return Color.FromArgb(Clamp255(F(0)), Clamp255(F(8)), Clamp255(F(4)));
    }

    // ---------- Players ----------

    private class Falling
    {
        public Falling(float x, float y, float width, float vx, Color color)
        {
            X = x;
            Y = y;
            Width = width;
            Vx = vx;
            Color = color;
        }

        public float X, Y, Vx, Vy;
        public float Width;
        public Color Color;
        public int Ticks;
    }

    private record Building(int X, int Width, int Height, List<(int X, int Y)> Windows);
    private record Cloud(float Y, float Width, float Offset, float Speed);
    private record Streak(float Y, float Length, float Offset, float Speed);

    /// <summary>One player: their tower, camera, effects and buttons.</summary>
    private class Player
    {
        public Player(int id, Tower tower, int seed)
        {
            Id = id;
            Tower = tower;
            Canvas = new LaneCanvas(tower.Width);
            var r = new Random(seed);
            var w = tower.Width;
            for (var x = -2; x < w;)
            {
                var bw = 4 + r.Next(6);
                var bh = 8 + r.Next(20);
                var windows = new List<(int, int)>();
                for (var yy = 2; yy < bh - 1; yy += 2)
                for (var xx = 1; xx < bw - 1; xx += 2)
                    if (r.NextDouble() < 0.45)
                        windows.Add((x + xx, yy));
                City.Add(new Building(x, bw, bh, windows));
                x += bw + (r.NextDouble() < 0.3 ? 1 : 0);
            }
            for (var i = 0; i < 7; i++)
                Clouds.Add(new Cloud(44 + i * 8 + (float)r.NextDouble() * 5, Math.Max(7, (10 + (float)r.NextDouble() * 12) * w / 64f),
                    (float)r.NextDouble() * 99, (4 + (float)r.NextDouble() * 6) / TicksPerSecond * (r.Next(2) == 0 ? 1 : -1)));
            for (var i = 0; i < 14; i++)
                Streaks.Add(new Streak(88 + (float)r.NextDouble() * 50, 3 + (float)r.NextDouble() * 7, (float)r.NextDouble() * 99,
                    (40 + (float)r.NextDouble() * 60) / TicksPerSecond));
        }

        public int Id { get; }
        public Tower Tower { get; }
        public LaneCanvas Canvas { get; }
        public readonly List<Building> City = new();
        public readonly List<Cloud> Clouds = new();
        public readonly List<Streak> Streaks = new();

        // Camera: world y at the bottom of the lane, and zoom (1 while playing; less as the reveal pulls back).
        public float Cam, Cam0, Scale = 1;
        public float Sx(float wx) => Tower.Width / 2f + (wx - Tower.Width / 2f) * Scale;
        public float Sy(float wy) => 64 - (wy - (Scale >= 0.999f ? MathF.Round(Cam) : Cam)) * Scale;
        public float Sy(float wy, float cam) => 64 - (wy - cam) * Scale;

        public bool Over, Missed, FinishPressed;
        public int OverTicks, GustsReceived;

        // Input, latched between frames and used on the next tick.
        public bool PendingDrop, PendingBrace, GreenWas, YellowWas;
        public (bool Red, bool Green, bool Blue, bool Yellow) LightsShown;
        public int LightsWrittenAt = -100;

        // Where the row was last drawn, and how far it moved since the frame before.
        public float? SeenX, PrevDrawX;
        public float SeenStep;
        public int? LastDrawn;
        public readonly List<int> Trail = new();

        // Effects.
        public readonly Particles Sparks = new(gravity: 0.01f);
        public readonly Particles Debris = new(gravity: 0.06f);
        public readonly FloatingText Pops = new();
        public readonly List<Ring> Rings = new();
        public readonly List<Falling> Falling = new();
        public readonly Sweep Sweep = new();
        public int Shake, Stop, FlashRow = -1, FlashTicks, PerfectLights, ChaseTicks;
    }
}
