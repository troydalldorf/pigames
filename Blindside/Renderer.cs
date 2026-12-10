using System.Drawing;
using Core.Display;
using Core.Effects;

namespace Blindside;

/// <summary>
/// Draws one robot's half of the panel: rows 32-59 are its first-person view, rows 60-63 (the edge
/// nearest the player) its status strip. Player 2's half goes through a RotatedDisplay, so this
/// always draws as if for player 1.
///
/// The maze is dark. Light comes from your own flashlight (worked out here per pixel, as a round
/// spot), the light map (the other robot's beam, flares, decoys, pads) and a whisper of ambient.
/// Light levels are dithered into a few hard steps, so beams fall off in visible pixel bands rather
/// than smooth gradients: the panel's pixels are part of the look. A 28-row view is wide-angle
/// (about 84°) so floor and ceiling stay in sight.
/// </summary>
internal sealed class Renderer
{
    private const int W = 64, Top = 32, ViewH = 28, Rows = 32;
    private const double Scale = 32, Fov = 0.9, Focal = W / 2.0 / Fov, Ambient = 0.035;
    private const int Levels = 5;

    private static readonly int[] Bayer = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };
    private static readonly Color[] SectorWalls =
    {
        Color.FromArgb(79, 163, 176), Color.FromArgb(200, 132, 60), Color.FromArgb(138, 108, 208), Color.FromArgb(127, 176, 74),
    };
    private static readonly Color Floor1 = Color.FromArgb(92, 84, 74), Floor2 = Color.FromArgb(70, 64, 57), Ceiling = Color.FromArgb(58, 64, 74);
    private static readonly Color Hud = Color.FromArgb(10, 10, 12), White = Color.FromArgb(240, 240, 235);
    private static readonly Color Glare = Color.FromArgb(255, 244, 190), Torchlight = Color.FromArgb(255, 220, 90), Sonar = Color.FromArgb(92, 255, 138);

    private static readonly string[] Front = { "...a....", "...d....", ".bbbbbb.", "bbebbebb", "bbbbbbbb", ".bbbbbb.", "..d..d..", ".dd..dd." };
    private static readonly string[] Back = { "...a....", "...d....", ".bbbbbb.", "bbbbbbbb", "bbbbbbbb", ".bbbbbb.", "..d..d..", ".dd..dd." };
    private static readonly string[] Base = { "..bbbb..", "bbbbbbbb" };
    private static readonly string[] Ember = { ".y.", "yYy", ".y." };
    private static readonly Dictionary<Gadget, string[]> Icons = new()
    {
        [Gadget.Sonar] = new[] { ".xxx.", "x...x", "x.x.x", "x...x", ".xxx." },
        [Gadget.Flare] = new[] { "..x..", ".xx..", ".xxx.", "xxxxx", ".xxx." },
        [Gadget.Decoy] = new[] { ".xxx.", "xxxxx", "x.x.x", "xxxxx", "x.x.x" },
        [Gadget.Static] = new[] { "..xx.", ".xx..", "xxxxx", "..xx.", ".xx.." },
    };
    private static readonly string[] Gun = { "..wcw..", "..ccc..", ".ccccc.", ".cdddc.", "ccdddcc", "ccdddcc" };

    private readonly Color[] buffer = new Color[W * Rows];
    private readonly double[] depth = new double[W];
    private readonly int[] wallTop = new int[W];
    private BlindsideGame game = null!;
    private Player me = null!, foe = null!;
    private double hz, c, s, planeX, planeY;
    private int other;

    public void Draw(IDisplay display, BlindsideGame g, Player self, Player them)
    {
        game = g;
        me = self;
        foe = them;
        other = 1 - me.Index;
        Array.Clear(buffer);
        double since = BlindsideGame.RespawnDelay - me.RespawnIn;

        if (!me.Dead || since < 0.6)
        {
            // Walking bobs the view a pixel.
            hz = ViewH / 2.0 + (Math.Sin(me.WalkPhase) > 0.55 ? 1 : 0);
            c = Math.Cos(me.Angle);
            s = Math.Sin(me.Angle);
            planeX = -s * Fov;
            planeY = c * Fov;
            DrawRoom();
            DrawBolt();
            DrawThings();
            DrawGlare();
            DrawFoeStatic();
            if (!me.Dead)
            {
                DrawTracer();
                DrawGun();
                DrawOwnStatic();
                DrawCrosshair();
            }
            DrawSonar();
            if (me.Dead) Dissolve(since / 0.6);
        }
        else Rebooting(since);

        if (me.Reboot > 0) Wipe(1 - me.Reboot / 0.5);
        if (game.Countdown > 0) Glyphs(((int)Math.Ceiling(game.Countdown)).ToString(), 3, White, 5);
        if (game.Winner != null) Ending();
        Shake();
        DrawStrip();
        DrawStatus();

        for (int y = 0; y < Rows; y++)
            for (int x = 0; x < W; x++)
            {
                var color = buffer[y * W + x];
                if ((color.R | color.G | color.B) != 0) display.SetPixel(x, Top + y, color);
            }
    }

    // ---- The maze ----

    private void DrawRoom()
    {
        for (int y = 0; y < ViewH; y++)
        {
            double dy = y + 0.5 - hz;
            if (Math.Abs(dy) < 0.5) continue;
            bool floor = dy > 0;
            double rowDistance = Scale / 2 / Math.Abs(dy), va = Math.Atan(dy / Focal);
            for (int x = 0; x < W; x++)
            {
                double t = (x + 0.5) / W, ha = Math.Atan((x + 0.5 - W / 2.0) / Focal);
                double fx = me.X + rowDistance * (c - planeX + 2 * planeX * t);
                double fy = me.Y + rowDistance * (s - planeY + 2 * planeY * t);
                double light = Ambient + Own(ha, va, rowDistance / Math.Cos(ha))
                    + game.Light.Floor(other, fx, fy) + game.Light.Floor(Lighting.Shared, fx, fy);
                if (!floor)
                {
                    // Lightning comes in through the roof, so the ceiling takes it straight on.
                    Lit(x, y, Ceiling, light * 0.5 + game.StormLight * 0.8);
                    continue;
                }
                // Marker lights set into the floor in the corner's colour: enough to find your way with
                // your own light off.
                double lx = fx - Math.Floor(fx), ly = fy - Math.Floor(fy);
                if (Math.Abs(lx - 0.5) < 0.07 && Math.Abs(ly - 0.5) < 0.07)
                {
                    Set(x, y, SectorWalls[Maze.Sector((int)fx, (int)fy)], 0.55);
                    continue;
                }
                bool odd = ((int)Math.Floor(fx * 2) + (int)Math.Floor(fy * 2) & 1) == 1;
                Lit(x, y, odd ? Floor1 : Floor2, light + game.StormLight);
            }
        }

        for (int x = 0; x < W; x++)
        {
            double cam = 2 * (x + 0.5) / W - 1, rx = c + planeX * cam, ry = s + planeY * cam;
            int mx = (int)me.X, my = (int)me.Y;
            double ddx = Math.Abs(1 / rx), ddy = Math.Abs(1 / ry);
            int stepX = rx < 0 ? -1 : 1, stepY = ry < 0 ? -1 : 1;
            double sdx = (rx < 0 ? me.X - mx : mx + 1 - me.X) * ddx;
            double sdy = (ry < 0 ? me.Y - my : my + 1 - me.Y) * ddy;
            bool side = false;
            int tile = 1;
            for (int n = 0; n < 64; n++)
            {
                if (sdx < sdy)
                {
                    sdx += ddx;
                    mx += stepX;
                    side = false;
                }
                else
                {
                    sdy += ddy;
                    my += stepY;
                    side = true;
                }
                tile = game.Maze[mx, my];
                if (tile != 0) break;
            }

            double distance = side ? sdy - ddy : sdx - ddx;
            depth[x] = distance;
            double along = side ? me.X + distance * rx : me.Y + distance * ry;
            along -= Math.Floor(along);
            int texX = (int)(along * 16);
            int face = side ? (stepY > 0 ? 2 : 3) : (stepX > 0 ? 0 : 1);
            int slot = Lighting.WallSlot(mx, my, face, (int)(along * Lighting.Bins));
            double spill = game.Light.Wall(other, slot) + game.Light.Wall(Lighting.Shared, slot);
            double height = Scale / distance, top = hz - height / 2, ha = Math.Atan(cam * Fov);
            wallTop[x] = Math.Max(0, (int)Math.Ceiling(top));
            var wall = SectorWalls[Maze.Sector(mx, my)];
            for (int y = Math.Max(0, (int)Math.Ceiling(top)); y < Math.Min(ViewH, top + height); y++)
            {
                int texY = (int)((y - top) / height * 16);
                double k = 1;
                if (tile == 1)
                {
                    if (texX % 8 == 0 || texY % 8 == 0) k = 0.55; // panel seams
                }
                else if (texX is 3 or 4 or 11 or 12) k = 1.3;     // pipes
                else if (texY == 10) k = 0.55;
                double fromMiddle = Math.Abs(y + 0.5 - hz) / (height / 2);
                double light = Ambient * 1.5 + Own(ha, Math.Atan((y + 0.5 - hz) / Focal), distance / Math.Cos(ha)) + spill * (1 - 0.35 * fromMiddle) + game.StormLight;
                Lit(x, y, wall, light * k * (side ? 0.8 : 1));
            }
        }
    }

    // Your own flashlight as a round spot, plus your muzzle flash.
    private double Own(double ha, double va, double distance)
    {
        if (me.Dead) return 0;
        double light = 0;
        if (me.TorchOn) light += Torch.Cone(Math.Sqrt(ha * ha + va * va)) * Torch.Falloff(distance, Torch.Range);
        if (me.Flash > 0) light += Torch.Falloff(distance, 3.2) * 1.3 * me.Flash / 0.12;
        return light;
    }

    private double LightAt(double x, double y)
    {
        double dx = x - me.X, dy = y - me.Y, d = Math.Sqrt(dx * dx + dy * dy);
        double ha = BlindsideGame.AngleDiff(me.Angle, Math.Atan2(dy, dx));
        return Ambient + Own(Math.Abs(ha), 0.15, d) + game.Light.Floor(other, x, y) + game.Light.Floor(Lighting.Shared, x, y) + game.StormLight;
    }

    // The storm's bolt, seen through the roof: drawn only on ceiling, so walls stand in front of it.
    private void DrawBolt()
    {
        if (game.Bolt is { } bolt) bolt.Draw(new CeilingCanvas(this));
    }

    // The other robot's Static: lightning erupts from it where it stands, shrinking with distance;
    // if it has you, one bolt reaches out of the screen towards you.
    private void DrawFoeStatic()
    {
        if (foe.Dead || foe.Charge <= 0 || foe.SeenCrackle is not { } crackle) return;
        if (!Project(foe.X, foe.Y, 0.45, out double sx, out double sy, out double f)) return;
        int ix = (int)sx;
        if (ix >= 0 && ix < W && depth[ix] < f - 0.3) return; // behind a wall: only its light gets through
        crackle.Radius = (float)Math.Clamp(11 / f, 3, 14);
        if (foe.Zapping) crackle.Touch((float)(W / 2.0 - sx + 32), (float)(ViewH + 2 - sy + 32));
        else crackle.Release();
        crackle.Draw(new ViewCanvas(this, (int)Math.Round(sx) - 32, (int)Math.Round(sy) - 32));
    }

    // Your own Static crackles up out of the gun; while it has the other robot, a bolt holds on it.
    private void DrawOwnStatic()
    {
        if (me.Charge <= 0 || me.SelfCrackle is not { } crackle) return;
        int ox = W / 2, oy = ViewH - Gun.Length - 1;
        if (me.Zapping && Project(foe.X, foe.Y, 0.45, out double tx, out double ty, out _))
            crackle.Touch((float)(tx - ox + 32), (float)(ty - oy + 32));
        else crackle.Release();
        crackle.Draw(new ViewCanvas(this, ox - 32, oy - 32));
    }

    // Lightning drawn round a local origin of (32, 32), shifted into the view and clipped to it.
    private sealed class ViewCanvas : IDisplay
    {
        private readonly Renderer r;
        private readonly int dx, dy;
        public ViewCanvas(Renderer r, int dx, int dy) => (this.r, this.dx, this.dy) = (r, dx, dy);
        public int Width => 64;
        public int Height => 64;
        public void SetPixel(int x, int y, Color color)
        {
            x += dx;
            y += dy;
            if (x < 0 || x >= W || y < 0 || y >= ViewH) return;
            r.Set(x, y, color);
        }
        public void Clear() { }
        public void Update(int? frameIntervalMs) { }
        public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) => throw new NotSupportedException();
        public void DrawLine(int x0, int y0, int x1, int y1, Color color) => throw new NotSupportedException();
        public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) => throw new NotSupportedException();
    }

    private sealed class CeilingCanvas : IDisplay
    {
        private readonly Renderer r;
        public CeilingCanvas(Renderer r) => this.r = r;
        public int Width => W;
        public int Height => ViewH;
        public void SetPixel(int x, int y, Color color)
        {
            if (x < 0 || x >= W || y < 1 || y >= r.wallTop[x] || y >= r.hz - 1) return;
            r.Set(x, y, color);
        }
        public void Clear() { }
        public void Update(int? frameIntervalMs) { }
        public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) => throw new NotSupportedException();
        public void DrawLine(int x0, int y0, int x1, int y1, Color color) => throw new NotSupportedException();
        public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) => throw new NotSupportedException();
    }

    // ---- Things in the maze ----

    private void DrawThings()
    {
        var things = new List<(double Forward, Action Draw)>();
        void Add(double x, double y, Action<double> draw)
        {
            double f = (x - me.X) * c + (y - me.Y) * s;
            if (f > 0.15) things.Add((f, () => draw(f)));
        }

        foreach (var pad in game.Pads)
            Add(pad.X, pad.Y, _ =>
            {
                double lit = LightAt(pad.X, pad.Y);
                Sprite(Base, pad.X, pad.Y, 0.5, 0, ch => (Color.FromArgb(70, 76, 88), lit), true);
                if (!pad.Ready) return;
                var color = BlindsideGame.GadgetColor(pad.Kind);
                double pulse = 0.65 + 0.35 * Math.Sin(game.Clock * 5);
                Sprite(Icons[pad.Kind], pad.X, pad.Y, 0.3, 0.32 + 0.04 * Math.Sin(game.Clock * 3), _ => (color, -pulse), true);
            });

        foreach (var f in game.Flares)
            Add(f.X, f.Y, _ => Sprite(Ember, f.X, f.Y, 0.18, 0, ch =>
                (ch == 'Y' ? Color.FromArgb(255, 250, 200) : Color.FromArgb(255, 120 + (int)(Math.Sin(game.Clock * 30) * 60 + 60), 40), -1), true));

        foreach (var d in game.Decoys)
            Add(d.X, d.Y, _ => Robot(d.X, d.Y, d.Angle, d.Owner, hologram: true, torch: true));

        if (!foe.Dead && (foe.Protected <= 0 || (int)(game.Clock * 10) % 2 == 0))
            Add(foe.X, foe.Y, _ => Robot(foe.X, foe.Y, foe.Angle, foe.Index, hologram: false, torch: foe.TorchOn));

        foreach (var (_, draw) in things.OrderByDescending(t => t.Forward)) draw();

        foreach (var q in game.Particles)
        {
            if (!Project(q.X, q.Y, q.Z, out double sx, out double sy, out double f)) continue;
            int x = (int)sx, y = (int)sy;
            if (x < 0 || x >= W || depth[x] < f) continue;
            double fade = Math.Min(1, q.Life / q.MaxLife * 2);
            Set(x, y, q.Color, fade);
            if (f < 1.2) Set(x + 1, y, q.Color, fade * 0.7); // close sparks are bigger
        }
    }

    private void Robot(double x, double y, double facing, int index, bool hologram, bool torch)
    {
        // Eyes glow only when it's facing you: come up behind it and it can't tell.
        double toMe = Math.Atan2(me.Y - y, me.X - x);
        bool facingMe = Math.Abs(BlindsideGame.AngleDiff(facing, toMe)) < 1.3;
        var body = BlindsideGame.PlayerColor(index);
        double lit = hologram ? -0.8 : LightAt(x, y);
        bool flicker = hologram && (int)(game.Clock * 20) % 7 == 0;
        Sprite(facingMe ? Front : Back, x, y, 0.62, 0, ch => ch switch
        {
            'e' => (White, -1.0),
            'a' => torch ? (body, -0.9) : (body, 0.0),
            'd' => (Color.FromArgb(body.R / 3, body.G / 3, body.B / 3), lit),
            _ => (body, lit),
        }, true, hologram ? (flicker ? 1 : 2) : 0);
    }

    /// <summary>
    /// Draws pixel art standing on the floor at (x, y). paint gives each character a colour and a
    /// light level; a negative level means "glows": drawn at that brightness, undithered.
    /// scanlines 2 draws every other row (a hologram), 1 shifts them (a hologram flickering).
    /// </summary>
    private void Sprite(string[] art, double x, double y, double width, double lift, Func<char, (Color, double)> paint, bool depthTest, int scanlines = 0)
    {
        if (!Project(x, y, 0, out double cx, out _, out double f)) return;
        int cols = art[0].Length, rows = art.Length;
        double cell = Scale / f * width / cols;
        double bottom = hz + Scale / f / 2 - lift * Scale / f, top = bottom - cell * rows, left = cx - cell * cols / 2;
        for (int px = Math.Max(0, (int)Math.Floor(left)); px < Math.Min(W, left + cell * cols); px++)
        {
            if (depthTest && depth[px] < f) continue;
            int u = (int)((px - left) / cell);
            if (u < 0 || u >= cols) continue;
            for (int py = Math.Max(0, (int)Math.Floor(top)); py < Math.Min(ViewH, bottom); py++)
            {
                int v = (int)((py - top) / cell);
                if (v < 0 || v >= rows || art[v][u] == '.') continue;
                if (scanlines == 2 && (py + (int)(game.Clock * 8)) % 2 == 0) continue;
                if (scanlines == 1 && py % 3 == 0) continue;
                var (color, light) = paint(art[v][u]);
                if (light < 0) Set(px, py, color, -light);
                else Lit(px, py, color, light);
            }
        }
    }

    private bool Project(double x, double y, double z, out double sx, out double sy, out double forward)
    {
        double dx = x - me.X, dy = y - me.Y;
        forward = dx * c + dy * s;
        double across = -dx * s + dy * c;
        sx = W / 2.0 * (1 + across / (forward * Fov));
        sy = hz - (z - 0.5) * Scale / forward;
        return forward > 0.15;
    }

    // Looking into the other robot's flashlight dazzles you.
    private void DrawGlare()
    {
        if (foe.Dead || !foe.TorchOn) return;
        double toMe = Math.Atan2(me.Y - foe.Y, me.X - foe.X), off = Math.Abs(BlindsideGame.AngleDiff(foe.Angle, toMe));
        if (off > Torch.Edge) return;
        if (!Project(foe.X, foe.Y, 0.55, out double sx, out double sy, out double f)) return;
        int ix = (int)sx;
        if (ix < 0 || ix >= W || depth[ix] < f) return;
        if (!game.LineOfSight(me.X, me.Y, foe.X, foe.Y)) return;
        double strength = Torch.Cone(off) * Torch.Falloff(f, Torch.Range + 2);
        // A small hot lens just above the eyes, a soft ring, and a dithered halo: the face stays readable.
        double radius = 1 + 2.5 * strength;
        sy -= Scale / f * 0.12;
        for (int y = (int)(sy - radius * 2); y <= sy + radius * 2; y++)
            for (int x = (int)(sx - radius * 2); x <= sx + radius * 2; x++)
            {
                double d = Math.Sqrt((x + 0.5 - sx) * (x + 0.5 - sx) + (y + 0.5 - sy) * (y + 0.5 - sy));
                if (d < 0.8) Set(x, y, White);
                else if (d < radius) Add(x, y, Glare, 0.45 * strength + 0.1);
                else if (d < radius * 2 && Dither(x, y, 0.45 * strength * (1 - (d - radius) / radius))) Add(x, y, Glare, 0.3);
            }
    }

    // ---- You ----

    private void DrawGun()
    {
        int top = ViewH - Gun.Length + (me.Flash > 0 ? 1 : 0), left = W / 2 - 4;
        var body = BlindsideGame.PlayerColor(me.Index);
        for (int v = 0; v < Gun.Length; v++)
            for (int u = 0; u < Gun[v].Length; u++)
            {
                char ch = Gun[v][u];
                if (ch == '.') continue;
                var (color, k) = ch switch
                {
                    'w' => (me.Cooldown <= 0 ? White : body, me.Cooldown <= 0 ? 0.9 : 0.4),
                    'd' => (body, 0.35),
                    _ => (body, 0.7),
                };
                Set(left + u, top + v, color, k);
            }
        if (me.Flash > 0)
            for (int y = top - 4; y < top; y++)
                for (int x = left; x < left + 7; x++)
                {
                    double d = Math.Sqrt((x - (left + 3)) * (x - (left + 3)) + (y - (top - 2)) * (y - (top - 2)));
                    if (d < 1.2) Set(x, y, White);
                    else if (d < 2.4) Set(x, y, Torchlight);
                }
    }

    private void DrawTracer()
    {
        if (me.TracerLife <= 0 || !Project(me.TracerX, me.TracerY, me.TracerZ, out double tx, out double ty, out _)) return;
        double x0 = W / 2.0 - 0.5, y0 = ViewH - Gun.Length - 1;
        var color = BlindsideGame.PlayerColor(me.Index);
        int steps = (int)Math.Max(Math.Abs(tx - x0), Math.Abs(ty - y0)) + 1;
        for (int i = 0; i <= steps; i++)
        {
            double t = (double)i / steps;
            int x = (int)Math.Round(x0 + (tx - x0) * t), y = (int)Math.Round(y0 + (ty - y0) * t);
            Set(x, y, i % 3 == 0 ? White : color);
        }
        for (int i = -1; i <= 1; i++)
        {
            Set((int)tx + i, (int)ty, White);
            Set((int)tx, (int)ty + i, White);
        }
    }

    // The crosshair lights up in your colour when a tag would land: a hint, not a lock.
    private void DrawCrosshair()
    {
        bool onTarget = foe.Protected <= 0 && game.OnTargetFor(me);
        var color = onTarget ? BlindsideGame.PlayerColor(me.Index) : White;
        double k = onTarget ? 1 : 0.35;
        int y = (int)hz - 1;
        Set(31, y, color, k);
        Set(32, y, color, k);
        if (onTarget)
        {
            Set(29, y, color, 0.6);
            Set(34, y, color, 0.6);
        }
    }

    private void DrawSonar()
    {
        if (me.SonarRing > 0)
        {
            double r = (1 - me.SonarRing / 0.6) * 42;
            for (int y = 0; y < ViewH; y++)
                for (int x = 0; x < W; x++)
                {
                    double d = Math.Sqrt((x + 0.5 - W / 2.0) * (x + 0.5 - W / 2.0) + (y + 0.5 - hz) * (y + 0.5 - hz) * 4);
                    if (Math.Abs(d - r) < 1.2) Add(x, y, Sonar, 0.8 * me.SonarRing / 0.6 + 0.2);
                }
        }
        // While sonar lasts, the other robot shows through walls as a blinking outline.
        if (me.SonarSees > 0 && !foe.Dead && (int)(game.Clock * 8) % 3 != 0)
            Sprite(Front, foe.X, foe.Y, 0.62, 0, _ => (Sonar, -0.9), false);
    }

    // ---- Effects over the whole view ----

    // Tagged: the view breaks up into static, then goes dark.
    private void Dissolve(double t)
    {
        var color = BlindsideGame.PlayerColor(me.Index);
        for (int y = 0; y < ViewH; y++)
        {
            int shift = Hash(y, (int)(game.Clock * 30)) % 7 == 0 ? Hash(y, 3) % 5 - 2 : 0;
            for (int x = 0; x < W; x++)
            {
                double h = Hash(x, y) / 1000.0;
                int i = y * W + x;
                if (h < t) buffer[i] = Hash(x + (int)(game.Clock * 60), y) % 4 == 0 ? Scaled(color, 0.6) : Color.Black;
                else if (shift != 0 && x + shift >= 0 && x + shift < W) buffer[i] = buffer[y * W + x + shift];
            }
        }
    }

    // Waiting to come back: two sleepy eyes and a progress bar in the dark.
    private void Rebooting(double since)
    {
        var color = BlindsideGame.PlayerColor(me.Index);
        double t = (since - 0.6) / (BlindsideGame.RespawnDelay - 0.6);
        bool open = (int)(game.Clock * 3) % 4 != 0;
        for (int x = 26; x < 30; x++) Set(x, open ? 10 : 11, White, open ? 0.8 : 0.4);
        for (int x = 34; x < 38; x++) Set(x, open ? 10 : 11, White, open ? 0.8 : 0.4);
        if (open)
        {
            Set(27, 9, White, 0.8);
            Set(35, 9, White, 0.8);
        }
        int width = (int)(t * 30);
        for (int x = 0; x < 30; x++) Set(17 + x, 17, color, x < width ? 0.9 : 0.15);
    }

    // Coming back: the view is redrawn line by line under a bright scanline.
    private void Wipe(double t)
    {
        int line = (int)(t * ViewH);
        for (int y = line; y < ViewH; y++)
            for (int x = 0; x < W; x++)
                buffer[y * W + x] = y == line ? Scaled(BlindsideGame.PlayerColor(me.Index), 0.9) : Color.Black;
    }

    private void Ending()
    {
        bool won = game.Winner == me;
        var color = won ? Color.FromArgb(255, 220, 90) : BlindsideGame.PlayerColor(me.Index);
        if (!won)
            for (int i = 0; i < W * ViewH; i++)
                if (Hash(i, (int)(game.Clock * 20)) % 3 == 0) buffer[i] = Scaled(buffer[i], 0.3);
        if ((int)(game.Clock * 4) % 2 == 0 || !won) Glyphs(won ? "WIN" : "LOSE", 2, color, 9);
        if (won)
            for (int x = 0; x < W; x++)
            {
                Set(x, 0, color, (x + (int)(game.Clock * 20)) % 4 == 0 ? 1 : 0.2);
                Set(x, ViewH - 1, color, (x - (int)(game.Clock * 20)) % 4 == 0 ? 1 : 0.2);
            }
    }

    private void Shake()
    {
        if (me.Shake <= 0) return;
        int dx = Hash((int)(game.Clock * 60), 1) % 3 - 1, dy = Hash((int)(game.Clock * 60), 2) % 3 - 1;
        var copy = (Color[])buffer.Clone();
        for (int y = 0; y < ViewH; y++)
            for (int x = 0; x < W; x++)
            {
                int sx = x - dx, sy = y - dy;
                buffer[y * W + x] = sx < 0 || sy < 0 || sx >= W || sy >= ViewH ? Color.Black : copy[sy * W + sx];
            }
    }

    // Row 0 is the seam between the halves and the radar strip: a sonar blip, or a warning flash
    // when the other robot has just pinged you.
    private void DrawStrip()
    {
        for (int x = 0; x < W; x++) Set(x, 0, Hud);
        if (me.Warned > 0 && (int)(game.Clock * 8) % 2 == 0)
            for (int x = 0; x < W; x++) Set(x, 0, Sonar, 0.6);
        if (me.SonarSees > 0 && !foe.Dead)
        {
            double rel = BlindsideGame.AngleDiff(me.Angle, Math.Atan2(foe.Y - me.Y, foe.X - me.X));
            int x = Math.Abs(rel) <= Math.PI / 2 ? (int)Math.Round(31.5 + rel / (Math.PI / 2) * 31) : rel < 0 ? 0 : W - 1;
            Set(x, 0, Sonar);
            Set(x + (x < W - 1 ? 1 : -1), 0, Sonar);
        }
    }

    // The strip at the player's edge: your tags, the gadget you carry, your flashlight, their tags.
    private void DrawStatus()
    {
        for (int y = ViewH; y < Rows; y++)
            for (int x = 0; x < W; x++)
                Set(x, y, Hud);
        int row = ViewH + 1;
        var mine = BlindsideGame.PlayerColor(me.Index);
        var theirs = BlindsideGame.PlayerColor(foe.Index);
        for (int i = 0; i < BlindsideGame.WinningScore; i++)
        {
            bool fresh = i == me.Tags - 1 && me.ScoreFlash > 0 && (int)(game.Clock * 10) % 2 == 0;
            Block(2 + i * 3, row, 2, fresh ? White : mine, i < me.Tags ? 1 : 0.15);
            Block(48 + i * 3, row, 2, theirs, i < foe.Tags ? 1 : 0.15);
        }
        if (me.Gadget != Gadget.None && (me.NewGadget <= 0 || (int)(game.Clock * 6) % 2 == 0))
            Block(25, row, 6, BlindsideGame.GadgetColor(me.Gadget));
        Block(34, row, 3, Torchlight, me.TorchOn ? 1 : 0.15);
    }

    // ---- Pixels ----

    private static readonly Dictionary<char, string> Font = new()
    {
        ['0'] = "111101101101111", ['1'] = "010110010010111", ['2'] = "111001111100111", ['3'] = "111001111001111",
        ['W'] = "101101101111101", ['I'] = "111010010010111", ['N'] = "101111111111101", ['L'] = "100100100100111",
        ['O'] = "111101101101111", ['S'] = "111100111001111", ['E'] = "111100111100111",
    };

    private void Glyphs(string text, int scale, Color color, int y)
    {
        int width = (text.Length * 4 - 1) * scale, x0 = (W - width) / 2;
        // Shadows first, then letters, so the drop shadow keeps them readable on a lit wall.
        for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < text.Length; i++)
            {
                if (!Font.TryGetValue(text[i], out var g)) continue;
                for (int b = 0; b < 15; b++)
                {
                    if (g[b] != '1') continue;
                    int gx = x0 + (i * 4 + b % 3) * scale, gy = y + b / 3 * scale;
                    for (int sy = 0; sy < scale; sy++)
                        for (int sx = 0; sx < scale; sx++)
                            if (pass == 0) Set(gx + sx + 1, gy + sy + 1, Color.Black);
                            else Set(gx + sx, gy + sy, color);
                }
            }
    }

    private void Block(int x, int y, int width, Color color, double k = 1)
    {
        for (int i = 0; i < width; i++)
        {
            Set(x + i, y, color, k);
            Set(x + i, y + 1, color, k);
        }
    }

    // A lit surface: light is stepped into a few levels with an ordered dither.
    private void Lit(int x, int y, Color color, double light)
    {
        double q = Math.Floor(light * Levels + (Bayer[(y & 3) * 4 + (x & 3)] + 0.5) / 16) / Levels;
        if (q <= 0) return;
        Set(x, y, color, Math.Min(q, 1.25));
    }

    private static bool Dither(int x, int y, double level) => level > (Bayer[(y & 3) * 4 + (x & 3)] + 0.5) / 16;

    private void Set(int x, int y, Color color, double k = 1)
    {
        if (x < 0 || y < 0 || x >= W || y >= Rows) return;
        buffer[y * W + x] = k == 1 ? color : Scaled(color, k);
    }

    private void Add(int x, int y, Color color, double k)
    {
        if (x < 0 || y < 0 || x >= W || y >= ViewH) return;
        var b = buffer[y * W + x];
        buffer[y * W + x] = Color.FromArgb(Clamp(b.R + color.R * k), Clamp(b.G + color.G * k), Clamp(b.B + color.B * k));
    }

    private static Color Scaled(Color color, double k) => Color.FromArgb(Clamp(color.R * k), Clamp(color.G * k), Clamp(color.B * k));

    private static int Clamp(double v) => v > 255 ? 255 : v < 0 ? 0 : (int)v;

    private static int Hash(int a, int b)
    {
        unchecked
        {
            uint h = (uint)(a * 374761393 + b * 668265263);
            h = (h ^ (h >> 13)) * 1274126177;
            return (int)((h ^ (h >> 16)) % 1000);
        }
    }
}
